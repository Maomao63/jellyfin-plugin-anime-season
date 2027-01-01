using System.Net;
using System.Text.Json;
using Jellyfin.Plugin.AnimeSeason.Core;
using Xunit;

namespace AnimeSeason.Tests;

public sealed class SonarrRequestsTests : IDisposable
{
    private const string Lookup = """
        [{"tvdbId":384432,"title":"Manner of Death","year":2020,"firstAired":"2020-11-30T00:00:00Z","genres":["Crime"],"seasons":[{"seasonNumber":1}]},
         {"tvdbId":400,"title":"Wound and Bandage","titleSlug":"wound","year":2027,"firstAired":"2027-01-05T00:00:00Z","genres":["Animation"],"images":[{"coverType":"poster"}],
          "seasons":[{"seasonNumber":0,"monitored":true},{"seasonNumber":1,"monitored":true}]}]
        """;

    // Season 1 off, season 2 on
    private const string Series = """
        {"id":9,"tvdbId":400,"title":"Wound and Bandage","titleSlug":"wound","monitored":true,"qualityProfileId":22,"year":2027,"firstAired":"2027-01-05T00:00:00Z","genres":["Animation"],"extra":{"kept":1},
         "seasons":[{"seasonNumber":0,"monitored":false},{"seasonNumber":1,"monitored":false,"statistics":{"episodeFileCount":0,"totalEpisodeCount":12}},{"seasonNumber":2,"monitored":true,"statistics":{"episodeFileCount":3,"totalEpisodeCount":12}}]}
        """;

    private readonly string _folder = Directory.CreateTempSubdirectory("anime-season-").FullName;
    private readonly FakeHttp _http = new();
    private readonly PickStore _picks;
    private readonly SonarrRequests _requests;
    private DirectSettings? _settings = new(new SonarrConnection("http://sonarr", "secret-test-value"), 20, "/anime", true);
    private string _anime = """{"id":5,"format":"TV","title":{"english":"Wound and Bandage"},"startDate":{"year":2027,"month":1,"day":5}}""";

    public SonarrRequestsTests()
    {
        _http.On("POST /", c => FakeHttp.Json("""{"data":{"Page":{"pageInfo":{"hasNextPage":false},"media":[""" + (c.Body.Contains("\"WINTER\"") ? _anime : string.Empty) + "]}}}"));
        _http.On("GET /Fribb/anime-lists/master/anime-list-full.json", """[{"anilist_id":1,"tvdb_id":1,"season":{"tvdb":1}}]""");
        _http.On("GET /api/v3/series", "[]");
        _http.On("GET /api/v3/series/lookup", Lookup);
        _http.On("GET /api/v3/episode", "[]");
        _http.On("POST /api/v3/series", "{}", HttpStatusCode.Created);
        _http.On("PUT /api/v3/series/9", "{}", HttpStatusCode.Accepted);
        _http.On("PUT /api/v3/episode/monitor", "[]", HttpStatusCode.Accepted);
        _http.On("POST /api/v3/command", "{}", HttpStatusCode.Created);
        var time = _time;
        _picks = new PickStore(_folder);
        var aniList = new AniListClient(_http.Client, time);
        var sonarr = new SonarrClient(_http.Client);
        var matcher = new SeriesMatcher(aniList, sonarr);
        _requests = new SonarrRequests(aniList, new MappingStore(_http.Client, time), sonarr, matcher, new AutoMatches(_folder, aniList, matcher, () => _settings?.Sonarr, time), _picks, () => _settings, time);
    }

    private readonly FakeTime _time = new(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private List<Call> Changes => _http.Calls.Where(c => c.Path.StartsWith("/api/v3", StringComparison.Ordinal) && c.Method != "GET").ToList();

    private Pick? Picked => _picks.Apply(new Dictionary<int, MapEntry>()).GetValueOrDefault(5) is { } e ? new Pick(e.TvdbId, e.TvdbSeason) : null;

    public void Dispose() => Directory.Delete(_folder, true);

    private void InSonarr(string series = Series)
    {
        _http.On("GET /api/v3/series", $"[{series}]");
        _http.On("GET /api/v3/series/9", series);
    }

    [Theory]
    [InlineData("SPRING")] // AniList does not answer for another season
    [InlineData("")]
    public async Task Title_of_the_last_season_can_be_requested(string broken)
    {
        _time.Now = new DateTimeOffset(2027, 4, 2, 12, 0, 0, TimeSpan.Zero);
        _http.On("POST /", c => broken.Length > 0 && c.Body.Contains(broken)
            ? FakeHttp.Json("{}", HttpStatusCode.InternalServerError)
            : FakeHttp.Json("""{"data":{"Page":{"pageInfo":{"hasNextPage":false},"media":[""" + (c.Body.Contains("\"WINTER\"") ? _anime : string.Empty) + "]}}}"));

        Assert.True((await Submit(1)).Ok);
    }

    private Task<RequestOutcome> Submit(params int[] seasons) => _requests.SubmitAsync(new DirectInput(5, 400, seasons, false));

    private static Dictionary<int, bool> Monitored(Call call)
        => JsonDocument.Parse(call.Body).RootElement.GetProperty("seasons").EnumerateArray().ToDictionary(s => s.GetProperty("seasonNumber").GetInt32(), s => s.GetProperty("monitored").GetBoolean());

    [Fact]
    public async Task Finds_a_new_series_without_tmdb()
    {
        var match = await _requests.MatchAsync(5, 0, Ct);

        Assert.Equal((400, false, 1, false, false), (match.Series!.TvdbId, match.Series.InSonarr, match.Season, match.Guessed, match.Missing));
        Assert.Equal([new SeasonInfo(1, 0, 0, false)], match.Seasons);
    }

    [Fact]
    public async Task Adds_a_new_series_with_the_picked_season_only()
    {
        Assert.Equal(new RequestOutcome(true, "Added to Sonarr."), await Submit(1));

        var call = Assert.Single(Changes);
        Assert.Equal("POST /api/v3/series", call.Route);
        var body = JsonDocument.Parse(call.Body).RootElement;
        Assert.Equal((400, 20, "/anime", "standard", true, true, "all"), (
            body.GetProperty("tvdbId").GetInt32(), body.GetProperty("qualityProfileId").GetInt32(), body.GetProperty("rootFolderPath").GetString(), body.GetProperty("seriesType").GetString(),
            body.GetProperty("seasonFolder").GetBoolean(), body.GetProperty("monitored").GetBoolean(), body.GetProperty("monitorNewItems").GetString()));
        Assert.Equal(("skip", true), (body.GetProperty("addOptions").GetProperty("monitor").GetString(), body.GetProperty("addOptions").GetProperty("searchForMissingEpisodes").GetBoolean()));
        Assert.Equal(1, body.GetProperty("images").GetArrayLength());
        Assert.Equal(new() { [0] = false, [1] = true }, Monitored(call));
        Assert.Equal("secret-test-value", call.Headers["X-Api-Key"]);
    }

    [Fact]
    public async Task Switches_on_only_the_picked_season_and_searches_it()
    {
        InSonarr();

        Assert.True((await Submit(1)).Ok);

        Assert.Equal(["PUT /api/v3/series/9", "POST /api/v3/command"], Changes.Select(c => c.Route));
        Assert.Equal(new() { [0] = false, [1] = true, [2] = true }, Monitored(Changes[0]));
        var sent = JsonDocument.Parse(Changes[0].Body).RootElement;
        Assert.Equal((22, 1), (sent.GetProperty("qualityProfileId").GetInt32(), sent.GetProperty("extra").GetProperty("kept").GetInt32()));
        Assert.Equal("all", sent.GetProperty("monitorNewItems").GetString());
        var search = JsonDocument.Parse(Changes[1].Body).RootElement;
        Assert.Equal(("SeasonSearch", 9, 1), (search.GetProperty("name").GetString(), search.GetProperty("seriesId").GetInt32(), search.GetProperty("seasonNumber").GetInt32()));
    }

    [Fact]
    public async Task Waking_a_series_wakes_only_the_picked_season()
    {
        InSonarr(Series.Replace("\"monitored\":true,\"qualityProfileId\"", "\"monitored\":false,\"qualityProfileId\""));
        _http.On("GET /api/v3/episode", """[{"id":31,"seasonNumber":1,"monitored":true},{"id":32,"seasonNumber":2,"monitored":true},{"id":33,"seasonNumber":2}]""");

        Assert.True((await Submit(1)).Ok);

        Assert.Equal("""{"episodeIds":[32],"monitored":false}""", Changes[0].Body);
        Assert.Equal(new() { [0] = false, [1] = true, [2] = false }, Monitored(Changes[1]));
        Assert.True(JsonDocument.Parse(Changes[1].Body).RootElement.GetProperty("monitored").GetBoolean());
    }

    [Fact]
    public async Task Search_can_be_switched_off()
    {
        _settings = _settings! with { Search = false };
        Assert.True((await Submit(1)).Ok);
        Assert.Contains("\"searchForMissingEpisodes\":false", Assert.Single(Changes).Body);

        InSonarr();
        _http.Calls.Clear();
        Assert.True((await Submit(1)).Ok);
        Assert.Equal(["PUT /api/v3/series/9"], Changes.Select(c => c.Route));
    }

    [Theory]
    [InlineData(false, 7)] // season TheTVDB does not list
    [InlineData(true, 7)]
    [InlineData(true, 2)] // already monitored
    [InlineData(false, 0)] // specials
    public async Task Refuses_without_a_change(bool inSonarr, int season)
    {
        if (inSonarr)
        {
            InSonarr();
        }

        Assert.False((await Submit(season)).Ok);
        Assert.Empty(Changes);
    }

    [Fact]
    public async Task Refuses_titles_that_are_not_on_the_page()
    {
        Assert.False((await _requests.SubmitAsync(new DirectInput(6, 400, [1], false))).Ok);
        Assert.False((await Submit()).Ok);
        _settings = null;
        Assert.False((await Submit(1)).Ok);
        Assert.Empty(Changes);
    }

    [Fact]
    public async Task Sonarrs_reason_is_shown()
    {
        _http.On("POST /api/v3/series", """[{"propertyName":"Path","errorMessage":"Path is already configured"}]""", HttpStatusCode.BadRequest);

        Assert.Equal(new RequestOutcome(false, "Sonarr answered with error 400. (Path is already configured)"), await Submit(1));
    }

    [Fact]
    public async Task Failed_search_is_told_but_the_season_stays_on()
    {
        InSonarr();
        _http.On("POST /api/v3/command", "{}", HttpStatusCode.InternalServerError);

        var outcome = await Submit(1);

        Assert.True(outcome.Ok);
        Assert.Contains("did not start the search", outcome.Message);
    }

    [Fact]
    public async Task Sequel_is_found_through_its_prequel_and_the_air_date()
    {
        _anime = """{"id":5,"format":"TV","title":{"english":"Another Name"},"startDate":{"year":2027,"month":1,"day":5},"relations":{"edges":[{"relationType":"PREQUEL","node":{"id":1,"type":"ANIME","format":"TV"}}]}}""";
        _http.On("GET /Fribb/anime-lists/master/anime-list-full.json", """[{"anilist_id":1,"tvdb_id":400,"season":{"tvdb":1}}]""");
        InSonarr(Series.Replace("2027-01-05", "2020-01-05").Replace("\"year\":2027", "\"year\":2020"));
        _http.On("GET /api/v3/episode", """[{"id":1,"seasonNumber":1,"airDate":"2020-01-05"},{"id":2,"seasonNumber":2,"airDate":"2027-01-06"}]""");

        var match = await _requests.MatchAsync(5, 0, Ct);

        Assert.Equal((400, 2, false, true), (match.Series!.TvdbId, match.Season, match.Guessed, match.Seasons[1].Monitored));
    }

    [Theory]
    [InlineData("TV", "all", true, false)]
    [InlineData("TV", "none", false, true)]
    [InlineData("OVA", "all", false, false)] // ends up among the specials
    public async Task Tells_whether_sonarr_takes_an_unlisted_season(string format, string newItems, bool taken, bool canTake)
    {
        _anime = """{"id":5,"format":"TV","title":{"english":"Later"},"startDate":{"year":2027,"month":1},"relations":{"edges":[{"relationType":"PREQUEL","node":{"id":1,"type":"ANIME","format":"TV"}}]}}""".Replace("\"format\":\"TV\",\"title\"", $"\"format\":\"{format}\",\"title\"", StringComparison.Ordinal);
        _http.On("GET /Fribb/anime-lists/master/anime-list-full.json", """[{"anilist_id":1,"tvdb_id":400,"season":{"tvdb":2}}]""");
        InSonarr(Series.Replace("\"qualityProfileId\"", $"\"monitorNewItems\":\"{newItems}\",\"qualityProfileId\"", StringComparison.Ordinal));

        var match = await _requests.MatchAsync(5, 0, Ct);

        Assert.Equal((400, 0, true, taken, canTake), (match.Series!.TvdbId, match.Season, match.Missing, match.Taken, match.CanTake));

        // Requesting it sets only the switch for new seasons
        var outcome = await _requests.SubmitAsync(new DirectInput(5, 400, [], false, true));
        Assert.Equal(canTake, outcome.Ok);
        if (canTake)
        {
            Assert.Equal("PUT /api/v3/series/9", Assert.Single(Changes, c => c.Route != "PUT /api/v3/episode/monitor").Route);
            Assert.Equal(new() { [0] = false, [1] = false, [2] = true }, Monitored(Changes[0]));
            Assert.Equal("all", JsonDocument.Parse(Changes[0].Body).RootElement.GetProperty("monitorNewItems").GetString());
        }
        else
        {
            Assert.Empty(Changes);
        }
    }

    [Fact]
    public async Task Season_that_is_not_listed_yet_is_not_guessed()
    {
        _anime = """{"id":5,"format":"TV","title":{"english":"Another Name"},"startDate":{"year":2027,"month":1,"day":5},"relations":{"edges":[{"relationType":"PREQUEL","node":{"id":1,"type":"ANIME","format":"TV"}}]}}""";
        _http.On("GET /Fribb/anime-lists/master/anime-list-full.json", """[{"anilist_id":1,"tvdb_id":400,"season":{"tvdb":2}}]""");
        InSonarr(Series.Replace("2027-01-05", "2020-01-05").Replace("\"year\":2027", "\"year\":2020"));

        var match = await _requests.MatchAsync(5, 0, Ct);

        Assert.Equal((400, 0, true), (match.Series!.TvdbId, match.Season, match.Missing));
    }

    [Fact]
    public async Task Without_a_certain_match_the_user_picks_and_the_pick_is_kept()
    {
        _anime = _anime.Replace("Wound and Bandage", "Something Else");
        Assert.Null((await _requests.MatchAsync(5, 0, Ct)).Series);
        Assert.Equal(2, (await _requests.SearchAsync("wound", Ct)).Count);
        Assert.Equal((400, 0), ((await _requests.MatchAsync(5, 400, Ct)).Series!.TvdbId, (await _requests.MatchAsync(5, 400, Ct)).Season));

        Assert.True((await Submit(1)).Ok);

        Assert.Equal(new Pick(400, 1), Picked);
        Assert.Equal(new Pick(400, 1), new PickStore(_folder).Apply(new Dictionary<int, MapEntry>())[5] is var e ? new Pick(e.TvdbId, e.TvdbSeason) : null);
    }

    [Fact]
    public async Task Requesting_another_season_does_not_change_which_one_the_anime_is()
    {
        InSonarr(Series.Replace("\"seasonNumber\":2,\"monitored\":true", "\"seasonNumber\":2,\"monitored\":false"));

        Assert.True((await Submit(2)).Ok);

        Assert.True(Picked is null or { Season: 1 });
    }

    [Fact]
    public async Task Link_only_remembers()
    {
        InSonarr();

        Assert.True((await _requests.SubmitAsync(new DirectInput(5, 400, [2], true))).Ok);

        Assert.Empty(Changes);
        Assert.Equal(new Pick(400, 2), Picked);
        Assert.False((await _requests.SubmitAsync(new DirectInput(5, 400, [1, 2], true))).Ok);
    }

    [Fact]
    public async Task Failed_lookup_leaves_the_search_by_hand()
    {
        _http.On("GET /api/v3/series/lookup", "{}", HttpStatusCode.ServiceUnavailable);

        Assert.Null((await _requests.MatchAsync(5, 0, Ct)).Series);
    }

    [Fact]
    public async Task Older_season_is_not_remembered_while_the_real_one_is_missing()
    {
        _anime = """{"id":5,"format":"TV","title":{"english":"Another Name"},"startDate":{"year":2027,"month":1,"day":5},"relations":{"edges":[{"relationType":"PREQUEL","node":{"id":1,"type":"ANIME","format":"TV"}}]}}""";
        _http.On("GET /Fribb/anime-lists/master/anime-list-full.json", """[{"anilist_id":1,"tvdb_id":400,"season":{"tvdb":2}}]""");
        InSonarr(Series.Replace("2027-01-05", "2020-01-05").Replace("\"year\":2027", "\"year\":2020").Replace("\"seasonNumber\":2,\"monitored\":true", "\"seasonNumber\":2,\"monitored\":false"));

        Assert.True((await Submit(2)).Ok);

        Assert.Null(Picked);
    }

    [Fact]
    public async Task Special_is_neither_offered_nor_requested()
    {
        _http.On("GET /Fribb/anime-lists/master/anime-list-full.json", """[{"anilist_id":5,"tvdb_id":400,"season":{"tvdb":0}}]""");

        var match = await _requests.MatchAsync(5, 0, Ct);

        Assert.True(match.Special);
        Assert.Empty(match.Seasons);
        Assert.False((await Submit(1)).Ok);
        Assert.Empty(Changes);
        Assert.Null(Picked);
    }

    [Fact]
    public async Task Special_in_sonarr_shows_its_episodes()
    {
        _anime = _anime.Replace("\"TV\"", "\"SPECIAL\",\"episodes\":1");
        _http.On("GET /Fribb/anime-lists/master/anime-list-full.json", """[{"anilist_id":5,"tvdb_id":400,"season":{"tvdb":0},"episode_offset":{"tvdb":1}}]""");
        InSonarr();
        _http.On("GET /api/v3/episode", """[{"id":31,"seasonNumber":0,"episodeNumber":2,"airDate":"2027-01-05","monitored":false,"hasFile":true}]""");

        Assert.Equal(new SpecialEpisodes(2, 1, 1, 0, false), (await _requests.MatchAsync(5, 0, Ct)).SpecialEpisodes);

        _http.On("GET /api/v3/episode", "", HttpStatusCode.BadGateway);
        var match = await _requests.MatchAsync(5, 0, Ct);
        Assert.True(match.Special);
        Assert.Null(match.SpecialEpisodes);
    }

    [Fact]
    public async Task Special_finds_back_from_a_wrong_pick()
    {
        _http.On("GET /Fribb/anime-lists/master/anime-list-full.json", """[{"anilist_id":5,"tvdb_id":400,"season":{"tvdb":0}}]""");
        InSonarr();
        _picks.Set(5, new Pick(384432, 1));

        var match = await _requests.MatchAsync(5, 400, Ct);
        Assert.True(match.Special);
        Assert.Empty(match.Seasons);
        Assert.False((await Submit(1)).Ok);
        Assert.False((await _requests.SubmitAsync(new DirectInput(5, 400, [2], true))).Ok);
        Assert.Equal(new Pick(384432, 1), Picked);

        Assert.False((await _requests.SubmitAsync(new DirectInput(5, 384432, [0], true))).Ok); // no special of that one
        Assert.False((await Submit(0)).Ok);
        Assert.True((await _requests.SubmitAsync(new DirectInput(5, 400, [0], true))).Ok);
        Assert.Null(Picked);
        Assert.Empty(Changes);
    }

    [Fact]
    public async Task Episodes_that_stayed_off_are_switched_on()
    {
        InSonarr();
        _http.On("GET /api/v3/episode", """[{"id":31,"seasonNumber":1,"monitored":false},{"id":32,"seasonNumber":2,"monitored":false}]""");

        Assert.True((await Submit(1)).Ok);

        Assert.Equal(["PUT /api/v3/series/9", "PUT /api/v3/episode/monitor", "POST /api/v3/command"], Changes.Select(c => c.Route));
        Assert.Equal("""{"episodeIds":[31],"monitored":true}""", Changes[1].Body);
    }

    // ---------- Queue ----------

    private SonarrQueue Queue() => new(new QueueStore(_folder), _requests, _time);

    [Fact]
    public async Task Queue_requests_once_the_tvdb_lists_it()
    {
        _http.On("GET /api/v3/series/lookup", "[]");
        var queue = Queue();

        Assert.Equal(new RequestOutcome(true, "In the queue."), await queue.AddAsync(5, 0, Guid.Empty, "Me"));
        Assert.Empty((await queue.CheckAsync(0, Ct))!);
        var entry = Assert.Single(queue.Current.Entries);
        Assert.Equal((QueueState.Waiting, "Wound and Bandage", "2027-01-05"), (entry.State, entry.Title, entry.Start));
        Assert.NotNull(entry.Checked);
        Assert.Empty(Changes);

        // Another start of Jellyfin, and its season has left the page
        _time.Now = new DateTimeOffset(2027, 8, 1, 12, 0, 0, TimeSpan.Zero);
        _http.On("GET /api/v3/series/lookup", Lookup);
        _http.On("POST /", c => FakeHttp.Json("""{"data":{"Page":{"pageInfo":{"hasNextPage":false},"media":[""" + (c.Body.Contains("\"ids\"") ? _anime : string.Empty) + "]}}}"));
        queue = Queue();
        Assert.Equal(["Wound and Bandage"], (await queue.CheckAsync(0, Ct))!);
        Assert.Empty((await queue.CheckAsync(0, Ct))!);

        Assert.Equal("/api/v3/series", Assert.Single(Changes).Path);
        Assert.Empty(queue.Current.Entries);
        Assert.Equal(5, Assert.Single(queue.Current.Done).AniListId);
    }

    [Fact]
    public async Task Queue_does_not_guess_a_season()
    {
        _anime = """{"id":5,"format":"TV","title":{"english":"Something New 2"},"startDate":{"year":2027,"month":1,"day":5},"relations":{"edges":[{"relationType":"PREQUEL","node":{"id":1,"type":"ANIME","format":"TV"}}]}}""";
        _http.On("GET /Fribb/anime-lists/master/anime-list-full.json", """[{"anilist_id":1,"tvdb_id":400,"season":{"tvdb":1}}]""");
        _http.On("GET /api/v3/series/lookup", Lookup.Replace("\"seasonNumber\":1,\"monitored\"", "\"seasonNumber\":2,\"monitored\""));
        var queue = Queue();

        await queue.AddAsync(5, 0, Guid.Empty, "Me");

        Assert.Equal(QueueState.Unsure, Assert.Single(queue.Current.Entries).State);
        Assert.Empty(Changes);
    }

    [Theory]
    [InlineData("", "unsure")] // no date yet
    [InlineData("2027-01-20", "done")]
    [InlineData("2026-11-05", "unsure")] // another season
    public async Task Queue_trusts_a_guess_only_if_the_episodes_allow_it(string aired, string state)
    {
        _anime = """{"id":5,"format":"TV","title":{"english":"Something New 2"},"startDate":{"year":2027,"month":1},"relations":{"edges":[{"relationType":"PREQUEL","node":{"id":1,"type":"ANIME","format":"TV"}}]}}""";
        _http.On("GET /Fribb/anime-lists/master/anime-list-full.json", """[{"anilist_id":1,"tvdb_id":400,"season":{"tvdb":1}}]""");
        // Season 1 on, season 2 off
        InSonarr(Series.Replace("\"seasonNumber\":1,\"monitored\":false", "\"seasonNumber\":1,\"monitored\":true").Replace("\"seasonNumber\":2,\"monitored\":true", "\"seasonNumber\":2,\"monitored\":false"));
        _http.On("GET /api/v3/episode", """[{"id":1,"seasonNumber":2,"episodeNumber":1,"airDate":"AIRED"}]""".Replace("AIRED", aired));
        var queue = Queue();

        await queue.AddAsync(5, 0, Guid.Empty, "Me");

        Assert.Equal(state, queue.Current.Entries.FirstOrDefault()?.State ?? "done");
        Assert.Equal(state == "done", Changes.Count > 0);
    }

    [Fact]
    public async Task Queue_keeps_what_fails_and_is_guarded()
    {
        _http.On("GET /api/v3/series", "", HttpStatusCode.BadGateway);
        var (me, other) = (Guid.NewGuid(), Guid.NewGuid());
        var queue = Queue();

        await queue.AddAsync(5, 0, me, "Me");
        var entry = Assert.Single(queue.Current.Entries);
        Assert.Equal((QueueState.Failed, null), (entry.State, entry.Checked));
        Assert.NotEmpty(entry.Note);

        Assert.False(queue.Remove(5, other, false).Ok);
        Assert.True(queue.Remove(5, me, false).Ok);
        Assert.Empty(queue.Current.Entries);

        File.WriteAllText(Path.Combine(_folder, "queue.json"), "broken");
        await Assert.ThrowsAsync<ServiceException>(() => Queue().AddAsync(5, 0, me, "Me"));
        Assert.Equal("broken", File.ReadAllText(Path.Combine(_folder, "queue.json")));
    }

    [Fact]
    public async Task Queue_does_not_take_another_season()
    {
        _anime = """{"id":5,"format":"TV","title":{"english":"Something New"},"startDate":{"year":2027,"month":1,"day":5}}""";
        _http.On("GET /Fribb/anime-lists/master/anime-list-full.json", """[{"anilist_id":5,"tvdb_id":400,"season":{"tvdb":2}}]""");
        var queue = Queue();
        await queue.AddAsync(5, 0, Guid.Empty, "Me"); // only season 1 is listed
        Assert.Equal(QueueState.Waiting, Assert.Single(queue.Current.Entries).State);
        Assert.Empty(Changes);
    }

    [Fact]
    public async Task Queue_leaves_a_turned_down_series()
    {
        var queue = Queue();
        await queue.AddAsync(5, 0, Guid.Empty, "Me", [400]); // would match by its title
        Assert.Equal(QueueState.Waiting, Assert.Single(queue.Current.Entries).State);
        Assert.Empty(Changes);
    }

    [Theory]
    [InlineData(QueueState.Unsure, false, 0)]
    [InlineData(QueueState.Waiting, false, 1)]
    [InlineData(QueueState.Waiting, true, 0)]
    public void Queue_drops_what_is_settled_by_hand(string state, bool link, int left)
    {
        var store = new QueueStore(_folder);
        store.Change(q => q with { Entries = [new QueueEntry(5, 0, "X", "", "", Guid.Empty, "", _time.Now, null, state, "")] });

        new SonarrQueue(store, _requests, _time).Settle(new DirectInput(5, 400, [1], link));

        Assert.Equal(left, store.Current.Entries.Count);
    }

    [Fact]
    public async Task Queue_asks_whether_the_user_still_may()
    {
        var queue = new SonarrQueue(new QueueStore(_folder), _requests, _time, _ => false);

        await queue.AddAsync(5, 0, Guid.NewGuid(), "Me");

        Assert.Equal(QueueState.Failed, Assert.Single(queue.Current.Entries).State);
        Assert.Empty(Changes);
    }
}
