using System.Net;
using Jellyfin.Plugin.AnimeSeason.Core;
using Xunit;

namespace AnimeSeason.Tests;

/// <summary>Titles the mapping list does not know, as the page shows them.</summary>
public sealed class AutoMatchesTests : IDisposable, ILibraryIndex
{
    private const string Lookup = "GET /api/v3/series/lookup";

    private readonly string _folder = Directory.CreateTempSubdirectory("anime-season-").FullName;
    private readonly FakeHttp _http = new();
    private readonly FakeTime _time = new(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
    private string _anime = """{"id":5,"format":"TV","title":{"english":"A Long English Name","native":"ダン活のススメ"},"startDate":{"year":2027,"month":1,"day":10}}""";

    public AutoMatchesTests()
    {
        _http.On("POST /", c => FakeHttp.Json("""{"data":{"Page":{"pageInfo":{"hasNextPage":false},"media":[""" + (c.Body.Contains("\"WINTER\"") ? _anime : string.Empty) + "]}}}"));
        _http.On("GET /Fribb/anime-lists/master/anime-list-full.json", """[{"anilist_id":1,"tvdb_id":400,"season":{"tvdb":1}}]""");
        _http.On("GET /api/v3/movie", "[]");
        _http.On("GET /api/v3/episode", "[]");
        InSonarr("Dan-Katsu", "");
        _http.On(Lookup, """[{"tvdbId":400,"title":"Dan-Katsu","firstAired":"2027-01-10T00:00:00Z","year":2027,"genres":["Animation"],"alternateTitles":[{"title":"ダン活のススメ"}],"seasons":[{"seasonNumber":1}]}]""");
    }

    public void Dispose() => Directory.Delete(_folder, true);

    public LibrarySnapshot Load(Guid userId, IReadOnlySet<int> tvdbIds, IReadOnlySet<int> tmdbTvIds, IReadOnlySet<int> tmdbMovieIds) => new([], []);

    private void InSonarr(string title, string more, int season = 1, int files = 0)
        => _http.On("GET /api/v3/series", $$$"""[{"id":9,"tvdbId":400,"title":"{{{title}}}"{{{more}}},"monitored":true,"seasons":[{"seasonNumber":{{{season}}},"monitored":true,"statistics":{"episodeFileCount":{{{files}}},"totalEpisodeCount":12} }]}]""");

    private SeasonPage Page(TimeSpan? patience = null)
    {
        var aniList = new AniListClient(_http.Client, _time);
        var sonarr = new SonarrClient(_http.Client);
        var matches = new AutoMatches(_folder, aniList, new SeriesMatcher(aniList, sonarr), () => new SonarrConnection("http://sonarr", "k"), _time);
        var arr = new ArrStatus(sonarr, new RadarrClient(_http.Client), () => new ArrSettings("http://sonarr", "k", "http://radarr", "k"), _time);
        return new SeasonPage(aniList, new MappingStore(_http.Client, _time), arr, this, () => true, _time, null, matches, patience ?? TimeSpan.FromSeconds(30));
    }

    private static async Task<(Card Card, bool Resolving)> Show(SeasonPage page, bool direct = true)
    {
        var view = await page.LoadAsync(Guid.NewGuid(), direct, TestContext.Current.CancellationToken);
        return (Assert.Single(view.Seasons.SelectMany(s => s.Items)), view.Resolving);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // also for users who stay with Seerr
    public async Task Title_only_the_search_finds_shows_what_sonarr_has(bool direct)
    {
        var (card, resolving) = await Show(Page(), direct);

        Assert.Equal(("requested", 12, false, false), (card.State, card.ArrTotal, card.Checking, resolving));
    }

    [Fact]
    public async Task Original_title_is_enough()
    {
        _http.On(Lookup, "[]");
        InSonarr("Another Name", ""","originalTitle":"ダン活のススメ","year":2027""");

        Assert.Equal("requested", (await Show(Page())).Card.State);
        Assert.DoesNotContain(_http.Calls, c => c.Route == Lookup);
    }

    [Fact]
    public async Task While_the_search_runs_nothing_is_offered()
    {
        var hold = new ManualResetEventSlim();
        var answer = """[{"tvdbId":400,"title":"Dan-Katsu","firstAired":"2027-01-10T00:00:00Z","year":2027,"genres":["Animation"],"alternateTitles":[{"title":"ダン活のススメ"}],"seasons":[{"seasonNumber":1}]}]""";
        _http.On(Lookup, _ =>
        {
            hold.Wait(TimeSpan.FromSeconds(10));
            return FakeHttp.Json(answer);
        });
        var page = Page(TimeSpan.Zero);

        var (card, resolving) = await Show(page);
        Assert.Equal((true, true), (card.Checking, resolving));

        hold.Set();
        for (var i = 0; i < 200 && resolving; i++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
            (card, resolving) = await Show(page);
        }

        Assert.Equal(("requested", false), (card.State, card.Checking));
    }

    [Fact]
    public async Task Results_are_kept_and_looked_up_again_later()
    {
        await Show(Page());
        var asked = _http.Calls.Count(c => c.Route == Lookup);
        Assert.Equal("requested", (await Show(Page())).Card.State); // after a restart
        Assert.Equal(asked, _http.Calls.Count(c => c.Route == Lookup));

        File.Delete(Path.Combine(_folder, "matches.json"));
        _http.On(Lookup, "[]");
        var page = Page();
        Assert.Equal("unmapped", (await Show(page)).Card.State);
        asked = _http.Calls.Count(c => c.Route == Lookup);
        await Show(page);
        Assert.Equal(asked, _http.Calls.Count(c => c.Route == Lookup));
        _time.Now += TimeSpan.FromHours(13);
        await Show(page);
        Assert.True(_http.Calls.Count(c => c.Route == Lookup) > asked);
    }

    [Fact]
    public async Task Failed_search_does_not_hide_the_page()
    {
        _http.On(Lookup, "{}", HttpStatusCode.ServiceUnavailable);

        var (card, resolving) = await Show(Page());

        Assert.Equal(("unmapped", false), (card.State, resolving));
    }

    [Fact]
    public async Task Sequel_shows_the_season_its_episodes_tell()
    {
        _anime = """{"id":5,"format":"TV","title":{"english":"Third Part"},"startDate":{"year":2027,"month":1,"day":10},"relations":{"edges":[{"relationType":"PREQUEL","node":{"id":1,"type":"ANIME","format":"TV"}}]}}""";
        _http.On(Lookup, "[]");
        InSonarr("Dan-Katsu", "", season: 3);
        _http.On("GET /api/v3/episode", """[{"id":1,"seasonNumber":3,"airDate":"2027-01-10"}]""");
        Assert.Equal(("requested", 12), (await Show(Page())).Card is var c ? (c.State, c.ArrTotal) : default);
    }

    [Fact]
    public async Task Sequel_without_its_season_is_not_listed_yet()
    {
        _anime = """{"id":5,"format":"TV","title":{"english":"Second Part"},"startDate":{"year":2027,"month":1,"day":10},"relations":{"edges":[{"relationType":"PREQUEL","node":{"id":1,"type":"ANIME","format":"TV"}}]}}""";
        _http.On(Lookup, "[]");
        InSonarr("Dan-Katsu", "", files: 12);

        var (card, _) = await Show(Page());

        Assert.Equal(("missing", true), (card.State, card.Unlisted));
    }
}
