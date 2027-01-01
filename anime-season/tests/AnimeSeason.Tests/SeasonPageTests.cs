using System.Net;
using System.Text.Json;
using Jellyfin.Plugin.AnimeSeason.Core;
using Xunit;

namespace AnimeSeason.Tests;

public class SeasonPageTests : ILibraryIndex
{
    private const string AniList = "POST /";
    private const string Mapping = "GET /Fribb/anime-lists/master/anime-list-full.json";
    private const string Sonarr = "GET /api/v3/series";
    private static readonly Guid Me = Guid.NewGuid();

    private readonly FakeTime _time = new(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeHttp _http = new();
    private readonly SeasonPage _page;
    private LibrarySnapshot? _library = new([], []);
    private bool _seerr = true;
    private int _libraryReads;

    public SeasonPageTests()
    {
        _http.On(AniList, call =>
        {
            var season = JsonDocument.Parse(call.Body).RootElement.GetProperty("variables").GetProperty("season").GetString();
            var id = season switch { "FALL" => 1, "WINTER" => 2, _ => 3 };
            return FakeHttp.Json("{\"data\":{\"Page\":{\"pageInfo\":{\"hasNextPage\":false},\"media\":[{\"id\":" + id + ",\"format\":\"TV\",\"episodes\":12}]}}}");
        });
        _http.On(Mapping, """[{"anilist_id":1,"tvdb_id":400,"themoviedb_id":{"tv":500},"season":{"tvdb":1,"tmdb":1}},{"anilist_id":2,"tvdb_id":401,"themoviedb_id":{"tv":501},"season":{"tvdb":1,"tmdb":1}}]""");
        _http.On(Sonarr, """[{"tvdbId":401,"monitored":true,"seasons":[{"seasonNumber":1,"monitored":true}]}]""");
        _http.On("GET /api/v3/movie", "[]");
        _page = Page();
    }

    private SeasonPage Page()
        => new(
            new AniListClient(_http.Client, _time),
            new MappingStore(_http.Client, _time),
            new ArrStatus(new SonarrClient(_http.Client), new RadarrClient(_http.Client), () => new("http://sonarr", "k", "http://radarr", "k"), _time),
            this,
            () => _seerr,
            _time);

    public LibrarySnapshot Load(Guid userId, IReadOnlySet<int> tvdbIds, IReadOnlySet<int> tmdbTvIds, IReadOnlySet<int> tmdbMovieIds)
    {
        _libraryReads++;
        return _library ?? throw new InvalidOperationException("database broken");
    }

    private async Task<SeasonPageView> Load(bool direct = false)
    {
        for (var i = 0; i < 400; i++)
        {
            var view = await _page.LoadAsync(Me, direct, TestContext.Current.CancellationToken);
            if (!view.Updating)
            {
                return view;
            }

            await Task.Delay(5, TestContext.Current.CancellationToken); // the tab asks again too
        }

        throw new InvalidOperationException("still updating");
    }

    [Fact]
    public async Task Shows_last_current_and_next_season()
    {
        _library = new([TestData.Series(400, 500, (1, 12))], []);

        var view = await Load();

        Assert.Equal([("last", "2026-SUMMER"), ("current", "2026-FALL"), ("next", "2027-WINTER")], view.Seasons.Select(s => (s.When, s.Key)));
        Assert.Equal(["unmapped", "present", "requested"], view.Seasons.Select(s => s.Items[0].State));
        Assert.Equal("ok", view.Seerr);
        Assert.Equal(("seerr", true), (view.SeriesVia, view.CanRequestFilms));
        Assert.Empty(view.Warnings);
    }

    [Fact]
    public async Task Links_to_sonarr_can_be_left_out()
    {
        _http.On(Sonarr, """[{"tvdbId":401,"titleSlug":"serie","monitored":true,"seasons":[{"seasonNumber":1,"monitored":true}]}]""");

        var view = await Load();

        Assert.Null(view.Seasons[1].Items[0].ArrLink);
        Assert.Equal(new ArrLink("Sonarr", "http://sonarr/series/serie"), view.Seasons[2].Items[0].ArrLink);
        Assert.All(view.WithoutArrLinks().Seasons.SelectMany(s => s.Items), i => Assert.Null(i.ArrLink));
        Assert.Equal("requested", view.WithoutArrLinks().Seasons[2].Items[0].State);
    }

    [Fact]
    public async Task Special_shows_its_episodes_in_sonarr()
    {
        _http.On(Mapping, """[{"anilist_id":1,"tvdb_id":401,"season":{"tvdb":0},"episode_offset":{"tvdb":1}},{"anilist_id":2,"tvdb_id":401,"season":{"tvdb":1}}]""");
        _http.On(Sonarr, """[{"id":9,"tvdbId":401,"monitored":true,"seasons":[{"seasonNumber":1,"monitored":true}]}]""");
        _http.On("GET /api/v3/episode", "[" + string.Join(",", Enumerable.Range(1, 13).Select(n => $$"""{"id":{{n}},"seasonNumber":0,"episodeNumber":{{n}},"hasFile":true}""")) + "]");

        var card = (await Load(direct: true)).Seasons[1].Items[0];
        Assert.Equal(("requested", 12, 12), (card.State, card.ArrHave, card.ArrTotal));
        await Load(direct: true);
        Assert.Single(_http.Calls, c => c.Path == "/api/v3/episode"); // kept for a minute

        _time.Now += TimeSpan.FromMinutes(2);
        _http.On("GET /api/v3/episode", "", HttpStatusCode.BadGateway);
        card = (await Load(direct: true)).Seasons[1].Items[0];
        Assert.Equal(("missing", true), (card.State, card.Special)); // the page still loads
    }

    [Fact]
    public async Task Special_follows_sonarr()
    {
        void Set(int files)
        {
            _http.On(Sonarr, $$$"""[{"id":9,"tvdbId":401,"monitored":true,"seasons":[{"seasonNumber":0,"statistics":{"episodeFileCount":{{{files}}},"totalEpisodeCount":13}}]}]""");
            _http.On("GET /api/v3/episode", "[" + string.Join(",", Enumerable.Range(1, 13).Select(n => $$"""{"id":{{n}},"seasonNumber":0,"episodeNumber":{{n}},"hasFile":{{(n <= files ? "true" : "false")}}}""")) + "]");
        }

        async Task<Card> Next()
        {
            _time.Now += TimeSpan.FromSeconds(15);
            return (await Load(direct: true)).Seasons[1].Items[0];
        }

        _http.On(Mapping, """[{"anilist_id":1,"tvdb_id":401,"season":{"tvdb":0},"episode_offset":{"tvdb":1}},{"anilist_id":2,"tvdb_id":401,"season":{"tvdb":1}}]""");
        Set(1);
        Assert.Equal(0, (await Next()).ArrHave);
        await Next();
        Assert.Single(_http.Calls, c => c.Path == "/api/v3/episode"); // nothing changed

        Set(13);
        Assert.Equal(("requested", 12), await Next() is var card ? (card.State, card.ArrHave) : default);
    }

    [Fact]
    public async Task Library_is_read_twice_a_minute_at_most()
    {
        await Load();
        await Load();
        Assert.Equal(1, _libraryReads);
        await _page.LoadAsync(Guid.NewGuid(), false, TestContext.Current.CancellationToken);
        Assert.Equal(2, _libraryReads); // another user sees other titles

        _time.Now += TimeSpan.FromSeconds(31);
        await Load();
        Assert.Equal(3, _libraryReads);
    }

    [Fact]
    public async Task Seerr_is_never_asked_for_the_page()
    {
        await Load();
        Assert.DoesNotContain(_http.Calls, c => c.Path.Contains("/api/v1/"));

        _seerr = false;
        var view = await Load();
        Assert.Equal(("off", "", false), (view.Seerr, view.SeriesVia, view.CanRequestFilms));
        Assert.Equal("requested", view.Seasons[2].Items[0].State);
    }

    [Fact]
    public async Task Series_go_to_sonarr_without_seerr()
    {
        _seerr = false;
        var view = await Load(direct: true);

        Assert.Equal(("sonarr", false), (view.SeriesVia, view.CanRequestFilms));
        Assert.All(view.Seasons.SelectMany(x => x.Items), i => Assert.True(i.Direct));
        _library = null;
        _time.Now += TimeSpan.FromSeconds(31);
        Assert.Equal("", (await Load(direct: true)).SeriesVia);
    }

    [Fact]
    public async Task Sonarr_down_still_shows_the_page()
    {
        _http.On(Sonarr, "", HttpStatusCode.BadGateway);

        var view = await Load();

        Assert.Equal(3, view.Seasons.Count);
        Assert.Equal("missing", view.Seasons[2].Items[0].State);
        Assert.Equal(("seerr", true), (view.SeriesVia, view.CanRequestFilms)); // Seerr refuses doubles itself
        Assert.Contains("Sonarr", Assert.Single(view.Warnings));
    }

    [Fact]
    public async Task Broken_library_or_mapping_locks_requests_and_warns()
    {
        _library = null;
        var view = await Load();
        Assert.Equal(("", false), (view.SeriesVia, view.CanRequestFilms)); // else titles you already have could be requested again
        Assert.Single(view.Warnings);

        _library = new([], []);
        _time.Now += TimeSpan.FromHours(25);
        _http.On(Mapping, "", HttpStatusCode.BadGateway);
        view = await Page().LoadAsync(Me, false, TestContext.Current.CancellationToken);
        Assert.Equal(("", false), (view.SeriesVia, view.CanRequestFilms));
        Assert.Single(view.Warnings);
    }

    [Fact]
    public async Task One_failing_season_does_not_hide_the_other()
    {
        _http.On(AniList, call => call.Body.Contains("FALL")
            ? FakeHttp.Json("{\"data\":{\"Page\":{\"media\":[{\"id\":1}]}}}")
            : FakeHttp.Json("{}", HttpStatusCode.InternalServerError));

        var view = await Load();

        Assert.Equal(("current", "2026-FALL"), Assert.Single(view.Seasons) is var s ? (s.When, s.Key) : default);
        Assert.Equal(2, view.Warnings.Count);
    }

    [Fact]
    public async Task AniList_down_is_an_error()
    {
        _http.On(AniList, "{}", HttpStatusCode.InternalServerError);

        await Assert.ThrowsAsync<ServiceException>(() => Load());
    }
}
