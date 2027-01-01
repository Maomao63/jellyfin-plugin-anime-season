using System.Net;
using System.Text.Json;
using Jellyfin.Plugin.AnimeSeason.Core;
using Xunit;

namespace AnimeSeason.Tests;

public class AniListClientTests
{
    private static readonly Season Fall = new("FALL", 2026);
    private readonly FakeTime _time = new(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeHttp _http = new();

    private AniListClient Client => _client ??= new AniListClient(_http.Client, _time);

    private AniListClient? _client;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Page(string media, bool more = false)
        => "{\"data\":{\"Page\":{\"pageInfo\":{\"hasNextPage\":" + (more ? "true" : "false") + "},\"media\":[" + media + "]}}}";

    [Fact]
    public async Task Reads_a_season()
    {
        _http.On("POST /", Page("""
            {"id":1,"format":"TV","status":"RELEASING","episodes":null,"averageScore":null,"title":{"english":null,"romaji":"Dandadan"},
             "startDate":{"year":2026,"month":10,"day":3},"endDate":{"year":null,"month":null,"day":null},
             "relations":{"edges":[{"relationType":"PREQUEL","node":{"id":7,"type":"ANIME","format":"TV","episodes":12}},
                                   {"relationType":"ADAPTATION","node":{"id":8,"type":"MANGA"}},
                                   {"relationType":"PREQUEL","node":{"id":9,"type":"MANGA"}}]}}
            """));

        var media = Assert.Single(await Client.SeasonAsync(Fall, Ct));

        Assert.Equal("Dandadan", media.DisplayTitle);
        Assert.Equal(0, media.Episodes ?? 0);
        Assert.Null(media.EndSeason());
        Assert.Equal([new Prequel(7, 12)], media.Prequels());
        var variables = JsonDocument.Parse(_http.Calls[0].Body).RootElement.GetProperty("variables");
        Assert.Equal("FALL", variables.GetProperty("season").GetString());
        Assert.Equal(2026, variables.GetProperty("year").GetInt32());
    }

    [Fact]
    public async Task Reads_at_most_four_pages()
    {
        _http.On("POST /", Page("""{"id":1}""", more: true));

        Assert.Equal(4, (await Client.SeasonAsync(Fall, Ct)).Count);
        Assert.Equal(4, _http.Calls.Count);
    }

    [Fact]
    public async Task Media_by_ids_asks_in_blocks_of_fifty()
    {
        _http.On("POST /", call =>
        {
            var ids = JsonDocument.Parse(call.Body).RootElement.GetProperty("variables").GetProperty("ids").EnumerateArray().Select(i => i.GetInt32());
            return FakeHttp.Json(Page(string.Join(",", ids.Select(i => $$"""{"id":{{i}}}"""))));
        });

        var media = await Client.MediaAsync(Enumerable.Range(1, 60).ToList(), Ct);

        Assert.Equal(60, media.Count);
        Assert.Equal(2, _http.Calls.Count);
    }

    [Fact]
    public async Task Season_is_cached_for_three_hours()
    {
        _http.On("POST /", Page("""{"id":1}"""));

        await Client.SeasonAsync(Fall, Ct);
        await Client.SeasonAsync(Fall, Ct);
        Assert.Single(_http.Calls);

        _time.Now += TimeSpan.FromMinutes(181);
        Assert.Single(await Client.SeasonAsync(Fall, Ct)); // the old answer, at once
        await _http.Reaches(2);

        _time.Now += TimeSpan.FromDays(8);
        _http.On("POST /", Page("""{"id":1},{"id":2}"""));
        Assert.Equal(2, (await Client.SeasonAsync(Fall, Ct)).Count); // too old to be shown
    }

    [Fact]
    public async Task Failed_refresh_returns_last_good_answer()
    {
        _http.On("POST /", Page("""{"id":1}"""));
        await Client.SeasonAsync(Fall, Ct);
        _http.On("POST /", "{}", HttpStatusCode.InternalServerError);
        _time.Now += TimeSpan.FromHours(4);

        Assert.Single(await Client.SeasonAsync(Fall, Ct));
        await _http.Reaches(2);
        Assert.Single(await Client.SeasonAsync(Fall, Ct));
        await _http.Reaches(2); // no second attempt within two minutes
    }

    [Fact]
    public async Task Failure_without_old_answer_throws_and_pauses()
    {
        _http.On("POST /", "{}", HttpStatusCode.InternalServerError);

        await Assert.ThrowsAsync<ServiceException>(() => Client.SeasonAsync(Fall, Ct));
        await Assert.ThrowsAsync<ServiceException>(() => Client.SeasonAsync(Fall, Ct));
        Assert.Single(_http.Calls);
    }

    [Fact]
    public async Task Graphql_errors_are_errors()
    {
        _http.On("POST /", """{"data":null,"errors":[{"message":"kaputt"}]}""");

        var ex = await Assert.ThrowsAsync<ServiceException>(() => Client.SeasonAsync(Fall, Ct));
        Assert.Contains("kaputt", ex.Message);
    }

    [Fact]
    public async Task Rate_limit_waits_and_retries()
    {
        var first = true;
        _http.On("POST /", _ =>
        {
            if (!first)
            {
                return FakeHttp.Json(Page("""{"id":1}"""));
            }

            first = false;
            var limited = FakeHttp.Json("{}", HttpStatusCode.TooManyRequests);
            limited.Headers.Add("Retry-After", "1");
            return limited;
        });

        Assert.Single(await Client.SeasonAsync(Fall, Ct));
        Assert.Equal(2, _http.Calls.Count);
    }

    [Fact]
    public async Task Parallel_calls_load_once()
    {
        _http.On("POST /", Page("""{"id":1}"""));

        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Client.SeasonAsync(Fall, Ct)));

        Assert.Single(_http.Calls);
    }

    [Fact]
    public async Task Failed_prequels_are_not_asked_for_again_at_once()
    {
        _http.On("POST /", "{}", HttpStatusCode.InternalServerError);
        var client = Client;
        await Assert.ThrowsAsync<ServiceException>(() => client.WithPrequelsAsync([TestData.Media(30, prequels: 20)], Ct));
        await Assert.ThrowsAsync<ServiceException>(() => client.WithPrequelsAsync([TestData.Media(30, prequels: 20)], Ct));
        Assert.Single(_http.Calls);

        _time.Now += TimeSpan.FromMinutes(3);
        await Assert.ThrowsAsync<ServiceException>(() => client.WithPrequelsAsync([TestData.Media(30, prequels: 20)], Ct));
        Assert.Equal(2, _http.Calls.Count);
    }

    [Fact]
    public async Task Prequels_are_loaded_step_by_step_and_cached()
    {
        // 30 -> 20 -> 10
        _http.On("POST /", call =>
        {
            var id = JsonDocument.Parse(call.Body).RootElement.GetProperty("variables").GetProperty("ids")[0].GetInt32();
            var prequel = id > 10 ? $$"""{"relationType":"PREQUEL","node":{"id":{{id - 10}},"type":"ANIME"} }""" : string.Empty;
            return FakeHttp.Json(Page($$$"""{"id":{{{id}}},"episodes":12,"relations":{"edges":[{{{prequel}}}]} }"""));
        });
        var seed = TestData.Media(30, prequels: 20);

        var all = await Client.WithPrequelsAsync([seed], Ct);
        await Client.WithPrequelsAsync([seed], Ct);

        Assert.Equal([10, 20, 30], all.Keys.Order());
        Assert.Equal(2, _http.Calls.Count);
    }

    [Fact]
    public async Task Unknown_prequel_is_not_asked_forever()
    {
        _http.On("POST /", Page(string.Empty));

        await Client.WithPrequelsAsync([TestData.Media(30, prequels: 20)], Ct);

        Assert.Single(_http.Calls);
    }
}
