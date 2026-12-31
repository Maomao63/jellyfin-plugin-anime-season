using System.Net;
using System.Text.Json;
using Jellyfin.Plugin.AnimeSeason.Core;
using Xunit;

namespace AnimeSeason.Tests;

public sealed class FinishRunnerTests : IDisposable
{
    private const string FallSource = "anime-season:2026-FALL";
    private const string SummerSource = "anime-season:2026-SUMMER";
    private static readonly Guid Me = Guid.NewGuid();
    private static readonly Guid Other = Guid.NewGuid();

    private readonly string _folder = Directory.CreateTempSubdirectory("anime-season-test").FullName;
    private readonly FakeTime _time = new(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeHttp _http = new();
    private readonly FakeLibrary _library = new();
    private readonly FakeWatchlist _watchlist = new();
    private readonly Dictionary<string, List<string>> _seasons = new();
    private readonly List<string> _mapping = [];
    private readonly List<Guid> _users = [Me];
    private readonly Dictionary<int, (int Have, int Total)[]> _sonarr = new();
    private readonly LibrarySeries _goblin = TestData.Series(400, 500, (1, 12));

    public FinishRunnerTests()
    {
        Add("FALL 2026", 100, "2026-10-05", "2026-12-21");
        Map(100, 400, 500);
        _sonarr[400] = [(12, 12)];
        _library.Of(Me).Series.Add(_goblin);

        _http.On("POST /", call =>
        {
            var v = JsonDocument.Parse(call.Body).RootElement.GetProperty("variables");
            var media = v.TryGetProperty("ids", out var ids)
                ? _seasons.Values.SelectMany(s => s).Where(m => ids.EnumerateArray().Any(i => m.Contains($"\"id\":{i.GetInt32()},")))
                : _seasons.GetValueOrDefault($"{v.GetProperty("season")} {v.GetProperty("year")}", []);
            return FakeHttp.Json("{\"data\":{\"Page\":{\"pageInfo\":{\"hasNextPage\":false},\"media\":[" + string.Join(",", media) + "]}}}");
        });
        _http.On("GET /Fribb/anime-lists/master/anime-list-full.json", _ => FakeHttp.Json("[" + string.Join(",", _mapping) + "]"));
        _http.On("GET /api/v3/series", _ => FakeHttp.Json(JsonSerializer.Serialize(_sonarr.Select(s => new
        {
            tvdbId = s.Key,
            title = "Series",
            seasons = s.Value.Select((x, i) => new { seasonNumber = i + 1, statistics = new { episodeFileCount = x.Have, totalEpisodeCount = x.Total } }),
        }))));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, true);

    private static string Date(string date)
    {
        var p = date.Split('-').Select(int.Parse).ToArray();
        return $$"""{"year":{{p[0]}},"month":{{p[1]}},"day":{{p[2]}}}""";
    }

    private void Add(string season, int id, string start, string? end, string status = "FINISHED", string format = "TV", int episodes = 12)
    {
        if (!_seasons.TryGetValue(season, out var list))
        {
            _seasons[season] = list = [];
        }

        list.Add("{\"id\":" + id + ",\"format\":\"" + format + "\",\"status\":\"" + status + "\",\"episodes\":" + episodes
            + ",\"title\":{\"romaji\":\"Anime " + id + "\"},\"startDate\":" + Date(start) + (end is null ? string.Empty : ",\"endDate\":" + Date(end)) + "}");
    }

    private void Map(int id, int tvdb, int tmdb, int season = 1)
        => _mapping.Add("{\"anilist_id\":" + id + ",\"tvdb_id\":" + tvdb + ",\"themoviedb_id\":{\"tv\":" + tmdb + "},\"season\":{\"tvdb\":" + season + ",\"tmdb\":" + season + "}}");

    // A new runner each time, as after a restart: only the state file and the caches of the services count.
    private FinishRunner Runner() => new(
        new AniListClient(_http.Client, _time),
        new MappingStore(_http.Client, _time),
        new SonarrClient(_http.Client),
        _library,
        _watchlist,
        () => new FinishSettings("http://sonarr", "k", _users),
        new FinishStateStore(_folder),
        _time);

    private Task<FinishSummary> Run() => Runner().RunAsync(Ct);

    private void SetGoblin(int files) => _library.Of(Me).Series[0] = _goblin with { Seasons = [_goblin.Seasons[0] with { Files = Enumerable.Range(1, files).Select(n => new EpisodeFile(n, null)).ToList() }] };

    [Fact]
    public async Task Finished_series_lands_in_autumn()
    {
        var summary = await Run();

        Assert.Equal([_goblin.Id], _watchlist.Last(Me, FallSource));
        Assert.Equal("Fall 2026-Finish", _watchlist.Calls.First(c => c.Source == FallSource).Name);
        Assert.Equal((1, 1), (summary.Checked, summary.Added));
        Assert.Contains("Anime 100: in Fall 2026-Finish", summary.Notes);
    }

    [Fact]
    public async Task Jellyfin_behind_sonarr_is_not_finished()
    {
        SetGoblin(11);

        var summary = await Run();

        Assert.Empty(_watchlist.Last(Me, FallSource));
        Assert.Equal(1, summary.Skipped);
        Assert.Contains(summary.Notes, n => n.Contains("11 of 12"));
    }

    [Fact]
    public async Task Growing_count_takes_it_out_until_complete()
    {
        await Run();
        _sonarr[400] = [(12, 13)];
        var summary = await Run();
        Assert.Empty(_watchlist.Last(Me, FallSource));
        Assert.Equal(1, summary.Removed);
        Assert.Contains(summary.Notes, n => n.Contains("removed (12 of 13 episodes)"));

        _sonarr[400] = [(13, 13)];
        SetGoblin(13);
        await Run();
        Assert.Equal([_goblin.Id], _watchlist.Last(Me, FallSource));
    }

    [Fact]
    public async Task Multiple_seasons_enter_the_season_id()
    {
        var show = TestData.Series(400, 500, (1, 12), (2, 3));
        _library.Of(Me).Series[0] = show;

        await Run();

        Assert.Equal([show.Season(1)!.Id], _watchlist.Last(Me, FallSource));
    }

    [Fact]
    public async Task Movie_in_library_is_finished_by_start_season()
    {
        Add("SUMMER 2026", 200, "2026-07-10", "2026-07-10", format: "MOVIE", episodes: 1);
        Add("FALL 2026", 201, "2026-10-10", null, status: "RELEASING", format: "MOVIE", episodes: 1);
        _mapping.Add("""{"anilist_id":200,"themoviedb_id":{"movie":[700]}}""");
        _mapping.Add("""{"anilist_id":201,"themoviedb_id":{"movie":[701]}}""");
        var film = new LibraryMovie(Guid.NewGuid(), 700);
        _library.Of(Me).Movies.Add(film);

        await Run();

        Assert.Equal([film.Id], _watchlist.Last(Me, SummerSource));
        Assert.Equal([_goblin.Id], _watchlist.Last(Me, FallSource));
    }

    [Theory]
    [InlineData("SUMMER 2026", "2026-07-09", "2026-10-01", SummerSource)] // Tomb Raider King
    [InlineData("FALL 2026", "2026-10-20", "2026-10-20", FallSource)] // Cyberpunk: Edgerunners 2
    [InlineData("SUMMER 2026", "2026-07-09", "2026-11-30", FallSource)]
    public async Task Belongs_to_the_season_it_ended_in(string listed, string start, string end, string source)
    {
        Add(listed, 300, start, end);
        Map(300, 410, 510);
        _sonarr[410] = [(12, 12)];
        var show = TestData.Series(410, 510, (1, 12));
        _library.Of(Me).Series.Add(show);

        await Run();

        Assert.Contains(show.Id, _watchlist.Last(Me, source));
        Assert.DoesNotContain(show.Id, _watchlist.Last(Me, source == FallSource ? SummerSource : FallSource));
    }

    private void MoveGoblinToSummer()
    {
        _seasons["FALL 2026"].Clear();
        Add("FALL 2026", 100, "2026-07-05", "2026-10-02");
    }

    [Fact]
    public async Task Moved_title_changes_the_category()
    {
        await Run();
        MoveGoblinToSummer();
        await Run();

        Assert.Empty(_watchlist.Last(Me, FallSource));
        Assert.Equal([_goblin.Id], _watchlist.Last(Me, SummerSource));
    }

    [Fact]
    public async Task Moved_title_dismissed_by_user_stays_out()
    {
        await Run();
        _watchlist.Dismissed.Add((Me, FallSource, _goblin.Id));
        MoveGoblinToSummer();

        await Run();
        Assert.Empty(_watchlist.Last(Me, SummerSource));
        await Run();
        Assert.Empty(_watchlist.Last(Me, SummerSource));
    }

    [Fact]
    public async Task Dismissed_title_does_not_return_under_a_season_id()
    {
        await Run();
        _watchlist.Dismissed.Add((Me, FallSource, _goblin.Id));
        var grown = _goblin with { Seasons = [.. _goblin.Seasons, new LibrarySeason(Guid.NewGuid(), 2, [new(1, null)])] };
        _library.Of(Me).Series[0] = grown;

        await Run();

        Assert.DoesNotContain(grown.Seasons[0].Id, _watchlist.Last(Me, FallSource));
    }

    [Fact]
    public async Task Title_of_a_deleted_category_does_not_return_in_another()
    {
        await Run();
        _watchlist.Deleted.Add(FallSource);
        MoveGoblinToSummer();

        await Run();
        await Run();

        Assert.Empty(_watchlist.Last(Me, SummerSource));
    }

    [Fact]
    public async Task Special_does_not_bring_in_its_parent_series()
    {
        // A finished mini series, filed under season 0 of an older show that is complete itself
        Add("FALL 2026", 101, "2026-10-05", "2026-11-05", format: "ONA", episodes: 4);
        Map(101, 410, 510, 0);
        _sonarr[410] = [(12, 12)];
        var parent = TestData.Series(410, 510, (1, 12));
        _library.Of(Me).Series.Add(parent);

        await Run();

        Assert.Equal([_goblin.Id], _watchlist.Last(Me, FallSource));
    }

    [Fact]
    public async Task Without_end_date_it_stays_in_its_season()
    {
        _seasons["FALL 2026"].Clear();
        Add("FALL 2026", 100, "2026-10-05", null);
        await Run();
        _time.Now = new DateTimeOffset(2027, 1, 10, 12, 0, 0, TimeSpan.Zero);

        await Run();

        Assert.Equal([_goblin.Id], _watchlist.Last(Me, FallSource));
        Assert.Empty(_watchlist.Last(Me, "anime-season:2027-WINTER"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Half_missing_library_keeps_the_missing_half(bool seriesMissing)
    {
        Add("FALL 2026", 201, "2026-10-10", "2026-10-10", format: "MOVIE", episodes: 1);
        _mapping.Add("""{"anilist_id":201,"themoviedb_id":{"movie":[701]}}""");
        var film = new LibraryMovie(Guid.NewGuid(), 701);
        _library.Of(Me).Movies.Add(film);
        await Run();
        if (seriesMissing)
        {
            _library.Of(Me).Series.Clear();
        }
        else
        {
            _library.Of(Me).Movies.Clear();
        }

        var summary = await Run();

        Assert.Equal(new[] { _goblin.Id, film.Id }.Order(), _watchlist.Last(Me, FallSource).Order());
        Assert.Equal(0, summary.Removed);
        Assert.Contains(summary.Notes, n => n.Contains("the entries stay"));
    }

    [Fact]
    public async Task Old_seasons_are_left_alone()
    {
        await Run();
        _watchlist.Calls.Clear();
        _time.Now = new DateTimeOffset(2027, 4, 10, 12, 0, 0, TimeSpan.Zero);

        await Run();

        Assert.Equal(["anime-season:2027-SPRING", "anime-season:2027-WINTER"], _watchlist.Calls.Select(c => c.Source).Distinct().Order());
    }

    [Fact]
    public async Task Long_runner_from_state_is_kept()
    {
        // Known since fall, seen again in winter: no longer in the lists of winter and spring
        _seasons["FALL 2026"].Clear();
        Add("FALL 2026", 100, "2026-10-05", "2027-02-20");
        _time.Now = new DateTimeOffset(2027, 2, 25, 12, 0, 0, TimeSpan.Zero);
        await Run();
        Assert.Equal([_goblin.Id], _watchlist.Last(Me, "anime-season:2027-WINTER"));

        _time.Now = new DateTimeOffset(2027, 4, 10, 12, 0, 0, TimeSpan.Zero);
        await Run();
        Assert.Equal([_goblin.Id], _watchlist.Last(Me, "anime-season:2027-WINTER"));
    }

    [Fact]
    public async Task Recipient_without_access_gets_nothing()
    {
        _users.Add(Other);

        await Run();

        Assert.Equal([_goblin.Id], _watchlist.Last(Me, FallSource));
        Assert.Empty(_watchlist.Last(Other, FallSource));
    }

    [Fact]
    public async Task Error_for_second_recipient_changes_nothing()
    {
        _users.Add(Other);
        _library.Failing = Other;

        await Assert.ThrowsAsync<ServiceException>(Run);
        Assert.Empty(_watchlist.Calls);
    }

    [Theory]
    [InlineData("POST /")]
    [InlineData("GET /Fribb/anime-lists/master/anime-list-full.json")]
    [InlineData("GET /api/v3/series")]
    public async Task Service_down_changes_nothing(string route)
    {
        _http.On(route, "", HttpStatusCode.InternalServerError);

        await Assert.ThrowsAsync<ServiceException>(Run);
        Assert.Empty(_watchlist.Calls);
    }

    [Fact]
    public async Task Empty_sonarr_changes_nothing()
    {
        _sonarr.Clear();

        await Assert.ThrowsAsync<ServiceException>(Run);
        Assert.Empty(_watchlist.Calls);
    }

    [Fact]
    public async Task Empty_library_with_known_titles_changes_nothing()
    {
        await Run();
        _watchlist.Calls.Clear();
        _library.Of(Me).Series.Clear();

        await Assert.ThrowsAsync<ServiceException>(Run);
        Assert.Empty(_watchlist.Calls);
    }

    [Fact]
    public async Task Broken_state_file_changes_nothing()
    {
        await File.WriteAllTextAsync(Path.Combine(_folder, "finish.json"), "{kaputt", Ct);

        await Assert.ThrowsAsync<ServiceException>(Run);
        Assert.Empty(_watchlist.Calls);
        Assert.Equal("{kaputt", await File.ReadAllTextAsync(Path.Combine(_folder, "finish.json"), Ct));
    }

    [Fact]
    public async Task Missing_watchlist_reports_reason()
    {
        _watchlist.Problem = "The Watchlist plugin is missing or older than 1.7.0.";

        var ex = await Assert.ThrowsAsync<ServiceException>(Run);
        Assert.Equal(_watchlist.Problem, ex.Message);
        Assert.Empty(_http.Calls);
    }

    [Theory]
    [InlineData("nameTaken", "already have a category")]
    [InlineData("deleted", "deleted")]
    public async Task Refused_category_is_noted(string status, string note)
    {
        _watchlist.Status = status;

        var summary = await Run();

        Assert.Equal(0, summary.Added);
        Assert.Contains(summary.Notes, n => n.Contains(note));
    }

    [Fact]
    public async Task Watchlist_error_stops_the_run()
    {
        _watchlist.Status = "error";

        await Assert.ThrowsAsync<ServiceException>(Run);
    }

    [Fact]
    public async Task Second_run_at_the_same_time_is_refused()
    {
        var release = new TaskCompletionSource();
        _watchlist.Wait = release.Task;
        var runner = Runner();
        var first = runner.RunAsync(Ct);
        await _watchlist.Entered.Task;

        var ex = await Assert.ThrowsAsync<ServiceException>(() => runner.RunAsync(Ct));
        Assert.Equal("A check is already running.", ex.Message);

        release.SetResult();
        await first;
        await runner.RunAsync(Ct);
    }

    private sealed class FakeLibrary : ILibraryIndex
    {
        private readonly Dictionary<Guid, (List<LibrarySeries> Series, List<LibraryMovie> Movies)> _content = new();

        public Guid? Failing { get; set; }

        public (List<LibrarySeries> Series, List<LibraryMovie> Movies) Of(Guid user)
        {
            if (!_content.TryGetValue(user, out var content))
            {
                _content[user] = content = ([], []);
            }

            return content;
        }

        public LibrarySnapshot Load(Guid userId, IReadOnlySet<int> tvdbIds, IReadOnlySet<int> tmdbTvIds, IReadOnlySet<int> tmdbMovieIds)
            => userId == Failing
                ? throw new ServiceException("kaputt")
                : new LibrarySnapshot(
                    Of(userId).Series.Where(s => tvdbIds.Contains(s.TvdbId) || tmdbTvIds.Contains(s.TmdbId)).ToList(),
                    Of(userId).Movies.Where(m => tmdbMovieIds.Contains(m.TmdbId)).ToList());
    }

    /// <summary>Behaves like the watchlist: remembers what it holds per source.</summary>
    private sealed class FakeWatchlist : IWatchlistSync
    {
        private readonly Dictionary<(Guid, string), HashSet<Guid>> _held = new();

        public string? Problem { get; set; }

        public string Status { get; set; } = "ok";

        public HashSet<string> Deleted { get; } = [];

        public Task Wait { get; set; } = Task.CompletedTask;

        public TaskCompletionSource Entered { get; } = new();

        public HashSet<(Guid User, string Source, Guid Item)> Dismissed { get; } = [];

        public List<(Guid User, string Source, string Name, IReadOnlyList<Guid> Items)> Calls { get; } = [];

        public IReadOnlyList<Guid> Last(Guid user, string source) => Calls.Last(c => c.User == user && c.Source == source).Items;

        public async Task<SyncResult> SyncAsync(Guid userId, string source, string name, IReadOnlyList<Guid> itemIds)
        {
            Calls.Add((userId, source, name, itemIds));
            Entered.TrySetResult();
            await Wait;
            var dismissed = Dismissed.Where(d => d.User == userId && d.Source == source).Select(d => d.Item).ToList();
            var status = Deleted.Contains(source) ? "deleted" : Status;
            if (status != "ok")
            {
                return new SyncResult(status, 0, 0, dismissed, "Text");
            }

            var before = _held.GetValueOrDefault((userId, source), []);
            var after = itemIds.Except(dismissed).ToHashSet();
            _held[(userId, source)] = after;
            return new SyncResult("ok", after.Except(before).Count(), before.Except(after).Count(), dismissed, string.Empty);
        }
    }
}
