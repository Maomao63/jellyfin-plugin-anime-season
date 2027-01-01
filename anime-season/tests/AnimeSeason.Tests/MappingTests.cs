using System.Net;
using Jellyfin.Plugin.AnimeSeason.Core;
using Xunit;

namespace AnimeSeason.Tests;

public class MappingTests
{
    private const string Route = "GET /Fribb/anime-lists/master/anime-list-full.json";

    private const string Json = """
        [
         {"anilist_id": 171018, "tvdb_id": 432832, "themoviedb_id": {"tv": 240411}, "season": {"tvdb": 1, "tmdb": 1}},
         {"anilist_id": 5, "themoviedb_id": {"movie": [920167]}},
         {"anilist_id": "broken"},
         {"anilist_id": 6, "tvdb_id": {"odd": true}},
         {"mal_id": 3}
        ]
        """;

    private readonly FakeTime _time = new(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeHttp _http = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static MapEntry Entry(int id, int tv = 0, int tvSeason = 0, int tvdb = 0, int tvdbSeason = 0, params int[] movies)
        => new(id, tv, movies, tvSeason, tvdb, tvdbSeason);

    private static readonly Dictionary<int, MapEntry> Entries = new[]
    {
        Entry(1, tv: 100, tvSeason: 2, tvdb: 1000, tvdbSeason: 2),
        Entry(2, movies: 500),
        Entry(3, tv: 300, tvSeason: 1, tvdb: 3000, tvdbSeason: 1),
        Entry(4, tv: 400, tvdb: 4000), // no season known
        Entry(5, tv: 600, movies: 601),
    }.ToDictionary(e => e.AniListId);

    [Fact]
    public async Task Broken_entry_does_not_sink_the_list()
    {
        _http.On(Route, Json);

        var entries = await new MappingStore(_http.Client, _time).EntriesAsync(Ct);

        Assert.Equal([5, 171018], entries.Keys.Order());
        Assert.Equal((240411, 1, 432832, 1), (entries[171018].TmdbTv, entries[171018].TmdbSeason, entries[171018].TvdbId, entries[171018].TvdbSeason));
        Assert.Equal([920167], entries[5].TmdbMovies);
    }

    [Fact]
    public async Task Special_keeps_its_place()
    {
        _http.On(Route, """[{"anilist_id":1,"tvdb_id":400,"season":{"tvdb":0},"episode_offset":{"tvdb":1}},{"anilist_id":2,"tvdb_id":400,"season":{"tvdb":0},"episode_offset":{"tmdb":3}}]""");

        var entries = await new MappingStore(_http.Client, _time).EntriesAsync(Ct);

        Assert.Equal((true, 1), (entries[1].Special, entries[1].TvdbOffset));
        Assert.Equal((true, 0), (entries[2].Special, entries[2].TvdbOffset));
    }

    [Fact]
    public async Task Failed_refresh_keeps_old_list()
    {
        _http.On(Route, Json);
        var store = new MappingStore(_http.Client, _time);
        await store.EntriesAsync(Ct);
        _http.On(Route, "", HttpStatusCode.BadGateway);

        _time.Now += TimeSpan.FromHours(25);
        Assert.Equal(2, (await store.EntriesAsync(Ct)).Count);
        await _http.Reaches(2);
        Assert.Equal(2, (await store.EntriesAsync(Ct)).Count);
        await _http.Reaches(2); // next attempt only after an hour

        _time.Now += TimeSpan.FromMinutes(61);
        await store.EntriesAsync(Ct);
        await _http.Reaches(3);
    }

    [Fact]
    public async Task First_failure_throws_and_pauses_five_minutes()
    {
        _http.On(Route, "", HttpStatusCode.BadGateway);
        var store = new MappingStore(_http.Client, _time);

        await Assert.ThrowsAsync<ServiceException>(() => store.EntriesAsync(Ct));
        await Assert.ThrowsAsync<ServiceException>(() => store.EntriesAsync(Ct));
        Assert.Single(_http.Calls);
    }

    [Fact]
    public async Task Empty_list_is_an_error()
    {
        _http.On(Route, "[]");

        await Assert.ThrowsAsync<ServiceException>(() => new MappingStore(_http.Client, _time).EntriesAsync(Ct));
    }

    [Fact]
    public void Tmdb_target()
    {
        Assert.Equal(new Target("tv", 100, 2, false), Targets.Tmdb(TestData.Media(1), Entries));
        Assert.Equal(new Target("movie", 500, 0, false), Targets.Tmdb(TestData.Media(2, "MOVIE"), Entries));
        Assert.Equal(new Target("movie", 601, 0, false), Targets.Tmdb(TestData.Media(5, "MOVIE"), Entries));
        Assert.Equal(new Target("tv", 600, 0, false), Targets.Tmdb(TestData.Media(5), Entries));
        Assert.Equal(new Target("tv", 300, 2, true), Targets.Tmdb(TestData.Media(9, prequels: 3), Entries));
        Assert.Equal(new Target("tv", 400, 0, true), Targets.Tmdb(TestData.Media(9, prequels: 4), Entries));
        Assert.Null(Targets.Tmdb(TestData.Media(9, "MOVIE", prequels: 3), Entries)); // a film must not inherit the series
        Assert.Null(Targets.Tmdb(TestData.Media(9), Entries));
    }

    [Fact]
    public void Tvdb_target()
    {
        Assert.Equal((1000, 2), Targets.Tvdb(TestData.Media(1), Entries));
        Assert.Equal((3000, 2), Targets.Tvdb(TestData.Media(9, prequels: 3), Entries));
        Assert.Equal((4000, 0), Targets.Tvdb(TestData.Media(9, prequels: 4), Entries));
        Assert.Null(Targets.Tvdb(TestData.Media(2, "MOVIE"), Entries));
        Assert.Null(Targets.Tvdb(TestData.Media(9), Entries));
    }
}
