using System.Net;
using Jellyfin.Plugin.AnimeSeason.Core;
using Xunit;

namespace AnimeSeason.Tests;

public class SeerrClientTests
{
    private static readonly SeerrConnection Conn = new("http://seerr:5055/", "secret-test-value");
    private readonly FakeHttp _http = new();
    private readonly SeerrClient _client;

    public SeerrClientTests() => _client = new SeerrClient(_http.Client);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Finds_the_account_or_nothing()
    {
        var id = Guid.Parse("0a1b2c3d-0000-0000-0000-000000000001");
        _http.On("GET /api/v1/user/jellyfin/0a1b2c3d000000000000000000000001", """{"id":4,"permissions":32}""");

        Assert.Equal(new SeerrUser(4, 32), await _client.FindUserAsync(Conn, id, Ct));
        Assert.Null(await _client.FindUserAsync(Conn, Guid.NewGuid(), Ct));
        Assert.Equal("secret-test-value", _http.Calls[0].Headers["X-Api-Key"]);
        Assert.False(_http.Calls[0].Headers.ContainsKey("X-API-User"));
    }

    [Fact]
    public async Task Seasons_know_what_is_still_open()
    {
        _http.On("GET /api/v1/tv/77", """
            {"seasons":[{"seasonNumber":0,"name":"Specials","episodeCount":3},{"seasonNumber":1,"name":"Season 1","episodeCount":12},
                        {"seasonNumber":2,"name":"Season 2","episodeCount":12},{"seasonNumber":3,"name":"Season 3","episodeCount":0},
                        {"seasonNumber":4,"name":"Season 4","episodeCount":1}],
             "mediaInfo":{"seasons":[{"seasonNumber":1,"status":5},{"seasonNumber":2,"status":1},{"seasonNumber":4,"status":7}],
                          "requests":[{"status":1,"is4k":false,"seasons":[{"seasonNumber":2}]},
                                      {"status":3,"is4k":false,"seasons":[{"seasonNumber":3}]},
                                      {"status":1,"is4k":true,"seasons":[{"seasonNumber":3}]}]}}
            """);

        var seasons = await _client.SeasonsAsync(Conn, 77, Ct);

        Assert.Equal([(1, false), (2, false), (3, true), (4, true)], seasons.Select(s => (s.Number, s.Requestable)));
    }

    [Fact]
    public async Task Search_returns_movies_and_series_only()
    {
        _http.On("GET /api/v1/search", """
            {"results":[{"mediaType":"tv","id":1,"name":"Series","firstAirDate":"2026-10-01","posterPath":"/a.jpg"},
                        {"mediaType":"person","id":2,"name":"Mensch"},
                        {"mediaType":"movie","id":3,"title":"Film","releaseDate":""}]}
            """);

        var hits = await _client.SearchAsync(Conn, "a & b/ü", Ct);

        Assert.Equal([new SeerrHit("tv", 1, "Series", 2026, "/a.jpg"), new SeerrHit("movie", 3, "Film", 0, null)], hits);
        Assert.Contains("query=a%20%26%20b%2F%C3%BC", _http.Calls[0].Query);
    }

    [Fact]
    public async Task Servers_prefer_anime_folder_and_profile()
    {
        _http.On("GET /api/v1/service/sonarr", """
            [{"id":0,"name":"Anime - Sonarr","is4k":false,"activeDirectory":"/tv","activeProfileId":1,"activeAnimeDirectory":"/anime","activeAnimeProfileId":7},
             {"id":1,"name":"Serien","is4k":false,"activeDirectory":"/tv","activeProfileId":2,"activeAnimeDirectory":"","activeAnimeProfileId":null}]
            """);

        Assert.Equal(
            [new SeerrServer(0, "Anime - Sonarr", false, 7, "/anime"), new SeerrServer(1, "Serien", false, 2, "/tv")],
            await _client.ServersAsync(Conn, "sonarr", Ct));
    }

    [Fact]
    public async Task Key_never_appears_in_messages()
    {
        _http.On("GET /api/v1/service/sonarr", """{"message":"secret-test-value"}""", HttpStatusCode.Forbidden);

        var ex = await Assert.ThrowsAsync<SeerrRefusedException>(() => _client.ServersAsync(Conn, "sonarr", Ct));

        Assert.DoesNotContain("secret-test-value", ex.ToString());
        await Assert.ThrowsAsync<ServiceException>(() => _client.ServersAsync(new SeerrConnection("nonsense", "secret-test-value"), "sonarr", Ct));
    }
}
