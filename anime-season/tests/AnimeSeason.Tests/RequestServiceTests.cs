using System.Net;
using System.Text.Json;
using Jellyfin.Plugin.AnimeSeason.Core;
using Xunit;

namespace AnimeSeason.Tests;

public class RequestServiceTests
{
    private const long Request = 32, AutoApproveMovie = 256, AutoApproveTv = 512, Advanced = 8192, ManageRequests = 16, Admin = 2, AutoApprove = 128;
    private const string Post = "POST /api/v1/request";
    private const string Put = "PUT /api/v1/request/55";
    private const string Delete = "DELETE /api/v1/request/55";
    private static readonly Guid Me = Guid.NewGuid();
    private static readonly RequestInput Series = new("tv", 77, [2]);
    private static readonly RequestInput Movie = new("movie", 88, []);

    private readonly FakeHttp _http = new();
    private readonly RequestService _service;
    private RequestSettings? _settings = new(new SeerrConnection("http://seerr", "secret-test-value"), 0, 0);

    public RequestServiceTests()
    {
        _http.On("GET /api/v1/service/sonarr", """[{"id":0,"name":"Anime - Sonarr","is4k":false,"activeDirectory":"/anime","activeProfileId":7},{"id":1,"name":"Serien","is4k":false,"isDefault":true,"activeDirectory":"/tv","activeProfileId":1}]""");
        _http.On("GET /api/v1/service/radarr", """[{"id":0,"name":"Movie Anime","is4k":false,"activeDirectory":"/anime-movie","activeProfileId":9},{"id":2,"name":"4K","is4k":true,"activeDirectory":"/4k","activeProfileId":3}]""");
        _http.On(Post, """{"id":55,"status":1,"seasons":[{"seasonNumber":2}]}""", HttpStatusCode.Created);
        _http.On(Put, "{}");
        _http.On(Delete, "", HttpStatusCode.NoContent);
        _service = new RequestService(new SeerrClient(_http.Client), () => _settings);
    }

    private void Account(long permissions) => _http.On($"GET /api/v1/user/jellyfin/{Me:N}", $$"""{"id":4,"permissions":{{permissions}}}""");

    private Task<RequestOutcome> Submit(RequestInput input) => _service.SubmitAsync(Me, input);

    private List<Call> Changes => _http.Calls.Where(c => c.Method != "GET").ToList();

    private static JsonElement Body(Call call) => JsonDocument.Parse(call.Body).RootElement;

    private static void AssertTarget(JsonElement body, int server, int profile, string folder)
        => Assert.Equal((server, profile, folder), (body.GetProperty("serverId").GetInt32(), body.GetProperty("profileId").GetInt32(), body.GetProperty("rootFolder").GetString()));

    [Theory]
    [InlineData(Request | Advanced)]
    [InlineData(ManageRequests)]
    [InlineData(Admin)]
    public async Task Advanced_user_requests_as_self_with_target(long permissions)
    {
        Account(permissions);

        Assert.True((await Submit(Series)).Ok);

        var call = Assert.Single(Changes);
        Assert.Equal((Post, "4"), (call.Route, call.Headers["X-API-User"]));
        var body = Body(call);
        AssertTarget(body, 0, 7, "/anime");
        Assert.Equal(("tv", 77), (body.GetProperty("mediaType").GetString(), body.GetProperty("mediaId").GetInt32()));
        Assert.Equal([2], body.GetProperty("seasons").EnumerateArray().Select(s => s.GetInt32()));
        Assert.False(body.TryGetProperty("userId", out _));
    }

    [Theory]
    [InlineData(Request | AutoApprove)]
    [InlineData(Request | AutoApproveMovie)]
    public async Task Auto_approve_user_goes_through_admin_with_userId(long permissions)
    {
        Account(permissions);

        Assert.True((await Submit(Movie)).Ok);

        var call = Assert.Single(Changes);
        Assert.False(call.Headers.ContainsKey("X-API-User"));
        Assert.Equal(4, Body(call).GetProperty("userId").GetInt32());
        AssertTarget(Body(call), 0, 9, "/anime-movie");
        Assert.False(Body(call).TryGetProperty("seasons", out _));
    }

    [Fact]
    public async Task Tv_auto_approve_does_not_cover_movies()
    {
        Account(Request | AutoApproveTv);

        await Submit(Movie);

        Assert.Equal([Post, Put], Changes.Select(c => c.Route));
    }

    [Fact]
    public async Task Plain_user_gets_target_added_afterwards()
    {
        Account(Request);

        var outcome = await Submit(Series);

        Assert.True(outcome.Ok);
        Assert.Contains("waiting for approval", outcome.Message);
        Assert.Equal([Post, Put], Changes.Select(c => c.Route));
        Assert.Equal("4", Changes[0].Headers["X-API-User"]);
        Assert.False(Body(Changes[0]).TryGetProperty("serverId", out _));
        Assert.False(Changes[1].Headers.ContainsKey("X-API-User"));
        AssertTarget(Body(Changes[1]), 0, 7, "/anime");
        Assert.Equal([2], Body(Changes[1]).GetProperty("seasons").EnumerateArray().Select(s => s.GetInt32()));
    }

    [Fact]
    public async Task Failed_target_withdraws_the_request()
    {
        Account(Request);
        _http.On(Put, "{}", HttpStatusCode.InternalServerError);

        var outcome = await Submit(Series);

        Assert.False(outcome.Ok);
        Assert.Equal([Post, Put, Delete], Changes.Select(c => c.Route));
        Assert.False(Changes[2].Headers.ContainsKey("X-API-User"));
    }

    [Fact]
    public async Task Failed_withdrawal_is_reported()
    {
        Account(Request);
        _http.On(Put, "{}", HttpStatusCode.InternalServerError).On(Delete, "{}", HttpStatusCode.InternalServerError);

        var outcome = await Submit(Series);

        Assert.False(outcome.Ok);
        Assert.Contains("Please check in Seerr", outcome.Message);
    }

    [Theory]
    [InlineData(9)] // deleted in Seerr
    [InlineData(2)] // a 4K server
    [InlineData(null)] // never chosen
    public async Task Missing_or_4k_target_sends_nothing(int? server)
    {
        Account(Admin);
        _settings = _settings! with { RadarrServerId = server };

        var outcome = await Submit(Movie);

        Assert.False(outcome.Ok);
        Assert.Contains("target", outcome.Message);
        Assert.Empty(Changes);
    }

    [Fact]
    public async Task Unknown_account_sends_nothing()
    {
        var outcome = await Submit(Series);

        Assert.False(outcome.Ok);
        Assert.Contains("No Seerr account", outcome.Message);
        Assert.Empty(Changes);
    }

    [Fact]
    public async Task Without_settings_nothing_is_sent()
    {
        _settings = null;

        Assert.False((await Submit(Series)).Ok);
        Assert.Empty(_http.Calls);
    }

    [Theory]
    [InlineData("tv", 77, new int[0])]
    [InlineData("tv", 77, new[] { 0 })]
    [InlineData("tv", 0, new[] { 1 })]
    [InlineData("person", 5, new[] { 1 })]
    public async Task Odd_input_sends_nothing(string type, int id, int[] seasons)
    {
        Account(Admin);

        Assert.False((await Submit(new RequestInput(type, id, seasons))).Ok);
        Assert.Empty(Changes);
    }

    [Theory]
    [InlineData(202, "No seasons available to request", "This season is already requested or available.")]
    [InlineData(409, "Request for this media already exists.", "This title is already requested.")]
    [InlineData(403, "Series Quota exceeded.", "You have reached your request limit in Seerr.")]
    [InlineData(403, "You do not have permission to make series requests.", "Your Seerr account may not request this.")]
    [InlineData(403, "This media is blocklisted.", "This title is blocked in Seerr.")]
    public async Task Refusals_are_shown_in_german(int status, string message, string expected)
    {
        Account(Request);
        _http.On(Post, $$"""{"message":"{{message}}"}""", (HttpStatusCode)status);

        var outcome = await Submit(Series);

        Assert.Equal((false, expected), (outcome.Ok, outcome.Message));
        Assert.Single(Changes);
    }

    [Theory]
    [InlineData(Admin)]
    [InlineData(Request | AutoApprove)]
    [InlineData(Request)]
    public async Task Every_post_has_is4k_false_and_no_ignoreQuota(long permissions)
    {
        Account(permissions);

        await Submit(Series);

        var body = Body(Changes[0]);
        Assert.False(body.GetProperty("is4k").GetBoolean());
        Assert.False(body.TryGetProperty("ignoreQuota", out _));
    }

    [Fact]
    public async Task Same_request_twice_runs_one_after_the_other()
    {
        Account(Admin);
        var running = 0;
        var overlap = false;
        _http.On(Post, _ =>
        {
            overlap |= Interlocked.Increment(ref running) > 1;
            Thread.Sleep(50);
            Interlocked.Decrement(ref running);
            return FakeHttp.Json("""{"id":55,"seasons":[]}""", HttpStatusCode.Created);
        });

        await Task.WhenAll(
            Task.Run(() => Submit(Series), TestContext.Current.CancellationToken),
            Task.Run(() => Submit(Series), TestContext.Current.CancellationToken));

        Assert.False(overlap);
    }
}
