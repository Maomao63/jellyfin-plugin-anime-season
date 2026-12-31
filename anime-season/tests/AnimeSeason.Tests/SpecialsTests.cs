using Jellyfin.Plugin.AnimeSeason.Core;
using Xunit;

namespace AnimeSeason.Tests;

public class SpecialsTests
{
    private static readonly SonarrSeries Show = new(400, "Series", [new(1, 12, 12, true, true)], 2023, true) { Id = 9 };

    // Episodes 2 to 4 are the anime; 1 is an OVA from years before, 5 a special of another title
    private static readonly SonarrEpisode[] Episodes =
    [
        new(5, 0, "2027-02-01", false, 5), new(4, 0, "2027-01-05", true, 4), new(3, 0, "2027-01-05", false, 3, true),
        new(2, 0, "2027-01-05", true, 2, true), new(1, 0, "2024-03-15", true, 1, true), new(6, 1, "2027-01-05", true, 2),
    ];

    private static Media Special(int? episodes = 3, int month = 1, int? day = 5, int year = 2027)
        => TestData.Media(1, "SPECIAL") with { Episodes = episodes, StartDate = new FuzzyDate(year, month, day) };

    private static Card Card(MapEntry entry, ArrSnapshot arr, LibrarySnapshot? library = null, bool direct = true)
        => Catalog.Build(new Season("FALL", 2026), [Special()], new Dictionary<int, MapEntry> { [1] = entry }, new Dictionary<int, Media>(), library ?? new([], []), arr, direct).Items[0];

    private static ArrSnapshot Sonarr(SpecialEpisodes? found) => ArrSnapshot.Empty with
    {
        Series = new Dictionary<int, SonarrSeries> { [400] = Show },
        Specials = found is null ? new Dictionary<int, SpecialEpisodes>() : new Dictionary<int, SpecialEpisodes> { [1] = found },
    };

    [Theory]
    [InlineData(1, 3, 2, 2, true)] // by the list
    [InlineData(0, 3, 2, 2, true)] // by the day
    [InlineData(4, 3, 2, 2, true)] // the list is out of date
    [InlineData(-1, 3, 2, 2, true)]
    [InlineData(3, 3, 4, 0, false)] // episode 5 is off, 6 not listed yet
    [InlineData(1, 1, 2, 1, false)] // there
    public void Finds_its_episodes(int offset, int count, int from, int files, bool wanted)
    {
        var found = Specials.Find(Special(count), offset, Show, Episodes)!;

        Assert.Equal((from, count, files, wanted), (found.From, found.Total, found.Files, found.Wanted));
    }

    [Fact]
    public void Without_a_place_or_a_day_it_stays_unknown()
    {
        Assert.Null(Specials.Find(Special(month: 6), 0, Show, Episodes));
        Assert.Null(Specials.Find(Special(day: null), 0, Show, Episodes));
        Assert.Null(Specials.Find(Special(), 1, Show, []));
        Assert.Equal(2, Specials.Find(Special(day: null), 1, Show, Episodes)!.From); // the list is enough
    }

    [Fact]
    public void Nothing_is_wanted_in_a_series_that_is_off()
        => Assert.False(Specials.Find(Special(), 1, Show with { Monitored = false }, Episodes)!.Wanted);

    [Fact]
    public void Unknown_count_and_unlisted_rest()
    {
        var open = Specials.Find(Special(null), 3, Show, Episodes)!;
        Assert.Equal((4, 0, true), (open.From, open.Total, open.Wanted));

        var waiting = Specials.Find(Special(), 1, Show, [new(2, 0, "2027-01-05", true, 2, true)])!;
        Assert.Equal((1, 0, false), (waiting.Files, waiting.Missing, waiting.Wanted));
    }

    [Fact]
    public void Card_shows_its_own_episodes()
    {
        var entry = new MapEntry(1, 500, [], 0, 400, 0, true, 1);

        var there = Card(entry, Sonarr(new(2, 3, 3, 0, false)));
        Assert.Equal(("requested", false, 3, 3), (there.State, there.Special, there.ArrHave, there.ArrTotal));
        Assert.Equal("requested", Card(entry, Sonarr(new(2, 3, 1, 2, true))).State);

        Assert.Equal("requested", Card(entry, Sonarr(new(2, 0, 1, 0, false))).State); // there, but AniList names no count yet
        Assert.Equal("missing", Card(entry, Sonarr(new(2, 0, 0, 1, false))).State);

        var off = Card(entry, Sonarr(new(2, 3, 1, 2, false)));
        Assert.Equal(("missing", true, false, 1, 3), (off.State, off.Special, off.Unlisted, off.ArrHave, off.ArrTotal));
        Assert.True(Card(entry, Sonarr(null)).Special);
        Assert.True(Card(entry, ArrSnapshot.Empty).Special);
        Assert.False(Card(entry, Sonarr(null), direct: false).Special); // Seerr goes on as before
    }

    [Fact]
    public void Card_shows_what_jellyfin_has()
    {
        LibrarySnapshot Library(params int[] numbers) => new([TestData.Series(400, 500, (1, 12)) with { Specials = numbers.Select(n => new EpisodeFile(n, null)).ToList() }], []);
        var entry = new MapEntry(1, 500, [], 0, 400, 0, true, 1);

        var card = Card(entry, Sonarr(new(2, 3, 3, 0, false)), Library(1, 2, 3, 4, 5));
        Assert.Equal(("present", 3, 3), (card.State, card.Have, card.Total));
        Assert.Equal(("present", 2), Card(entry, ArrSnapshot.Empty, Library(1, 2, 3)) is var c ? (c.State, c.Have) : default); // the list tells the place
        LibrarySnapshot Tmdb(int tvdb) => new([Library(2, 3).Series[0] with { TvdbId = tvdb }], []);
        Assert.Equal("present", Card(entry, ArrSnapshot.Empty, Tmdb(0)).State); // Jellyfin only knows the TMDB id
        Assert.Equal("missing", Card(entry, ArrSnapshot.Empty, Tmdb(401)).State); // TheTVDB numbers that one differently
        Assert.Equal("missing", Card(entry, ArrSnapshot.Empty, Library(1, 5)).State);
        Assert.Equal("missing", Card(entry with { TvdbOffset = 0 }, ArrSnapshot.Empty, Library(1, 2, 3)).State); // unknown place
    }

    [Fact]
    public void Picks_and_matches_do_not_make_it_a_season()
    {
        var folder = Directory.CreateTempSubdirectory("anime-season-").FullName;
        try
        {
            var picks = new PickStore(folder);
            var list = new Dictionary<int, MapEntry> { [1] = new(1, 0, [], 0, 400, 0, true, 1) };
            picks.Set(1, new Pick(400, 2)); // from before the list knew it
            Assert.True(picks.Apply(list)[1].Special);

            picks.Set(1, new Pick(401, 1));
            Assert.Equal((401, 1, false, 400), picks.Apply(list)[1] is var e ? (e.TvdbId, e.TvdbSeason, e.Special, e.SpecialOf) : default);
            Assert.True(SeriesMatcher.IsSpecial(Special(), Show, picks.Apply(list)));

            File.WriteAllText(Path.Combine(folder, "matches.json"), """{"1":{"TvdbId":400,"Season":2,"Until":"2027-01-01T00:00:00+00:00"}}""");
            var http = new FakeHttp();
            var aniList = new AniListClient(http.Client, TimeProvider.System);
            var matches = new AutoMatches(folder, aniList, new SeriesMatcher(aniList, new SonarrClient(http.Client)), () => null, TimeProvider.System);
            Assert.True(matches.Apply(list)[1].Special);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
