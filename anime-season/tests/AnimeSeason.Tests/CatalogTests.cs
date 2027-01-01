using Jellyfin.Plugin.AnimeSeason.Core;
using Xunit;

namespace AnimeSeason.Tests;

public class CatalogTests
{
    private static readonly Season Fall = new("FALL", 2026);
    private static readonly LibrarySnapshot Empty = new([], []);

    private static MapEntry Map(int id, int tmdb, int season, int tvdb = 0) => new(id, tmdb, [], season, tvdb, tvdb > 0 ? season : 0);

    private static Card One(Media media, MapEntry[] entries, LibrarySnapshot library, ArrSnapshot? arr = null, params Media[] known)
        => Catalog.Build(Fall, [media], entries.ToDictionary(e => e.AniListId), known.Append(media).ToDictionary(m => m.Id), library, arr ?? ArrSnapshot.Empty).Items[0];

    private static LibrarySnapshot With(params LibrarySeries[] series) => new(series, []);

    private static ArrSnapshot Sonarr(params SonarrSeason[] seasons)
        => ArrSnapshot.Empty with { Series = new Dictionary<int, SonarrSeries> { [400] = new(400, "Series", seasons) } };

    private static ArrSnapshot Radarr(int tmdb, bool monitored, bool hasFile, int year = 2026, params string[] titles)
        => ArrSnapshot.Empty with { Films = [new(tmdb, titles, year, monitored, hasFile)] };

    [Fact]
    public void Season_monitored_in_sonarr_is_requested()
    {
        var arr = Sonarr(new(1, 12, 12, true), new(2, 0, 12, true), new(3, 0, 12, false), new(4, 3, 12, false));

        Assert.Equal("requested", One(TestData.Media(1), [Map(1, 500, 2, 400)], Empty, arr).State);
        Assert.Equal("missing", One(TestData.Media(1), [Map(1, 500, 3, 400)], Empty, arr).State);
        Assert.Equal("requested", One(TestData.Media(1), [Map(1, 500, 4, 400)], Empty, arr).State); // files there, Jellyfin has not seen them yet
        Assert.Equal("missing", One(TestData.Media(1), [Map(1, 500, 5, 400)], Empty, arr).State); // not in Sonarr yet
        Assert.Equal("missing", One(TestData.Media(1), [Map(1, 500, 0, 400)], Empty, arr).State); // season unknown
        Assert.Equal("missing", One(TestData.Media(1), [Map(1, 500, 2, 401)], Empty, arr).State);
    }

    [Fact]
    public void Undated_film_in_radarr_is_recognised()
    {
        var film = TestData.Media(1, "MOVIE", prequels: 9) with { Title = new MediaTitle("Pole", null, "ポールプリンセス!!"), StartDate = new FuzzyDate(2027, 1, 29) };
        var arr = Radarr(77, true, false, 0, "ポールプリンセス!!");

        Assert.Equal([77], Catalog.WithTitles([film], new Dictionary<int, MapEntry>(), arr)[1].TmdbMovies);
    }

    [Fact]
    public void Alternative_titles_never_make_a_sequel_season_one()
    {
        var show = new SonarrSeries(400, "Foo", [new(1, 12, 12, true, true)], 2025, true) { AltTitles = ["Foo 2nd Season", "Fuu"] };
        var arr = ArrSnapshot.Empty with { Series = new Dictionary<int, SonarrSeries> { [400] = show } };
        Media Named(string title, params int[] prequels) => TestData.Media(1, prequels: prequels) with { Title = new MediaTitle(title, null, null), StartDate = new FuzzyDate(2026, 1, 1) };

        Assert.Empty(Catalog.WithTitles([Named("Foo 2nd Season", 9)], new Dictionary<int, MapEntry>(), arr));
        Assert.Equal((400, 1), Catalog.WithTitles([Named("Fuu")], new Dictionary<int, MapEntry>(), arr)[1] is var e ? (e.TvdbId, e.TvdbSeason) : default);
    }

    [Fact]
    public void Direct_requests_need_the_whole_season_monitored()
    {
        // Season 2: only its first episode is monitored, so later ones would be missed
        var arr = Sonarr(new(1, 2, 12, true, true), new(2, 0, 12, true), new(3, 12, 12, false));
        Card Direct(int season, string format = "TV") => Catalog.Build(Fall, [TestData.Media(1, format)], new Dictionary<int, MapEntry> { [1] = Map(1, 500, season, 400) }, new Dictionary<int, Media>(), Empty, arr, true).Items[0];

        Assert.Equal(("requested", true, 2, 12), (Direct(1).State, Direct(1).Direct, Direct(1).ArrHave, Direct(1).ArrTotal));
        Assert.Equal("missing", Direct(2).State);
        Assert.Equal("requested", Direct(3).State);
        Assert.False(Direct(1, "MOVIE").Direct);

        // A TMDB title is not needed, a series on TheTVDB is
        Assert.Equal("missing", Catalog.Build(Fall, [TestData.Media(1)], new Dictionary<int, MapEntry> { [1] = TestData.Tvdb(1, 999, 1) }, new Dictionary<int, Media>(), Empty, arr, true).Items[0].State);
        Assert.Equal("unmapped", Catalog.Build(Fall, [TestData.Media(1)], new Dictionary<int, MapEntry>(), new Dictionary<int, Media>(), Empty, arr, true).Items[0].State);
    }

    [Fact]
    public void Next_season_is_found_through_its_prequel()
    {
        // World's Finest Assassin: season 1 is there, the list does not know season 2 yet
        var arr = Sonarr(new(1, 12, 12, true), new(2, 0, 12, true));

        Assert.Equal("requested", One(TestData.Media(2, prequels: 1), [Map(1, 118821, 1, 400)], With(TestData.Series(400, 118821, (1, 12))), arr, TestData.Media(1)).State);
    }

    [Theory]
    [InlineData(true, true, true, 12, "requested")] // Sonarr adds new seasons by itself
    [InlineData(true, false, true, 25, "requested")] // the new part is in the season Sonarr still waits for
    [InlineData(true, false, true, 12, "missing")]
    [InlineData(true, false, false, 25, "missing")]
    [InlineData(false, true, true, 25, "missing")] // the series is paused
    public void Part_without_a_season_of_its_own_in_sonarr(bool monitored, bool newSeasons, bool lastMonitored, int total, string state)
    {
        // One Punch Man "Season 3 Part 2": guessed as season 4, Sonarr keeps it in season 3
        var show = new SonarrSeries(400, "Series", [new(2, 12, 12, monitored), new(3, 12, total, monitored && lastMonitored)], 2015, monitored, newSeasons);
        var arr = ArrSnapshot.Empty with { Series = new Dictionary<int, SonarrSeries> { [400] = show } };

        Assert.Equal(state, One(TestData.Media(2, prequels: 1), [Map(1, 500, 3, 400)], Empty, arr, TestData.Media(1)).State);
        Assert.Equal("missing", One(TestData.Media(2, "OVA", prequels: 1), [Map(1, 500, 3, 400)], Empty, arr, TestData.Media(1)).State);
    }

    [Theory]
    [InlineData(1, true, false, "NOT_YET_RELEASED", "requested", 12)] // one episode "TBA" so far
    [InlineData(1, false, false, "NOT_YET_RELEASED", "missing", 1)]
    [InlineData(0, false, true, "NOT_YET_RELEASED", "requested", 12)] // not listed, Sonarr adds it by itself
    [InlineData(0, false, false, "NOT_YET_RELEASED", "missing", 0)]
    [InlineData(11, true, false, "FINISHED", "requested", 11)] // over: TheTVDB's count is final
    public void Announced_sequel_shows_what_sonarr_will_do(int listed, bool monitored, bool newSeasons, string status, string state, int total)
    {
        // Berserk of Gluttony: AniList knows only the month of season 2, TheTVDB no date
        var sequel = TestData.Media(2, status: status, prequels: 1) with { StartDate = new FuzzyDate(2027, 4, null) };
        SonarrSeason first = new(1, 12, 12, true, true);
        var show = new SonarrSeries(400, "Series", listed > 0 ? [first, new(2, 0, listed, monitored, monitored)] : [first], 2023, true, newSeasons);
        var arr = ArrSnapshot.Empty with { Series = new Dictionary<int, SonarrSeries> { [400] = show } };
        var entries = new Dictionary<int, MapEntry> { [1] = Map(1, 500, 1, 400) };
        var known = new Dictionary<int, Media> { [1] = TestData.Media(1), [2] = sequel };

        var card = Catalog.Build(Fall, [sequel], entries, known, With(TestData.Series(400, 500, (1, 12))), arr, true).Items[0];

        Assert.Equal((state, 0, total), (card.State, card.ArrHave, card.ArrTotal));
    }

    [Fact]
    public void Season_the_user_switched_off_stays_missing()
    {
        var show = new SonarrSeries(400, "Series", [new(1, 12, 12, true), new(2, 0, 12, false), new(3, 0, 12, true)], 2015, true, true);

        Assert.Equal("missing", One(TestData.Media(1), [Map(1, 500, 2, 400)], Empty, ArrSnapshot.Empty with { Series = new Dictionary<int, SonarrSeries> { [400] = show } }).State);
    }

    [Theory]
    [InlineData("Murciélago", 2027, "TV", true)]
    [InlineData("MURCIÉLAGO", 2026, "TV", true)]
    [InlineData("Murciélago: The Long Subtitle", 2027, "TV", true)]
    [InlineData("Murciélago", 2019, "TV", false)]
    [InlineData("Murciélago 2", 2027, "TV", false)]
    [InlineData("Murciélago", 2027, "MOVIE", false)]
    public void Unmapped_series_is_found_in_sonarr_by_title(string title, int year, string format, bool found)
    {
        var media = TestData.Media(1, format) with { Title = new MediaTitle("Murcielago Romaji", "MURCIÉLAGO", null), StartDate = new FuzzyDate(2027, 1, 9) };
        var arr = ArrSnapshot.Empty with { Series = new Dictionary<int, SonarrSeries> { [470] = new(470, title, [new(1, 0, 12, true)], year, true, true) } };

        var entries = Catalog.WithTitles([media], new Dictionary<int, MapEntry>(), arr);

        Assert.Equal(found ? "requested" : "unmapped", One(media, [.. entries.Values], Empty, arr).State);
    }

    [Fact]
    public void Title_helps_when_the_list_names_a_series_sonarr_does_not_have()
    {
        // Dark Machine: the list and Sonarr use different TVDB entries for the same show
        var media = TestData.Media(1) with { Title = new MediaTitle("Dark Machine", null, null), StartDate = new FuzzyDate(2026, 10, 14) };
        var arr = ArrSnapshot.Empty with { Series = new Dictionary<int, SonarrSeries> { [480] = new(480, "DARK MACHINE", [new(1, 10, 11, true)], 2026, true, true) } };

        var entries = Catalog.WithTitles([media], new Dictionary<int, MapEntry> { [1] = new(1, 500, [], 1, 452, 1) }, arr);

        Assert.Equal((480, 1, 500), (entries[1].TvdbId, entries[1].TvdbSeason, entries[1].TmdbTv));
        Assert.Equal("requested", One(media, [.. entries.Values], Empty, arr).State);
    }

    [Fact]
    public void Sequel_after_a_special_belongs_to_the_series()
    {
        var special = TestData.Media(1, "SPECIAL", episodes: 1);
        MapEntry[] entries = [new(1, 500, [], 0, 400, 0, true)];
        ArrSnapshot Arr(bool newSeasons) => ArrSnapshot.Empty with { Series = new Dictionary<int, SonarrSeries> { [400] = new(400, "Series", [new(1, 13, 13, true)], 2023, true, newSeasons) } };

        Assert.Equal("requested", One(TestData.Media(2, prequels: 1), entries, Empty, Arr(true), special).State);
        Assert.Equal("missing", One(TestData.Media(2, prequels: 1), entries, Empty, Arr(false), special).State);
    }

    [Fact]
    public void Card_links_to_radarr_or_sonarr()
    {
        var arr = ArrSnapshot.Empty with
        {
            Series = new Dictionary<int, SonarrSeries> { [400] = new(400, "Series", [], Url: "http://s/series/serie") },
            Films = [new(77, ["Film"], 2026, false, false, "http://r/movie/77")],
        };

        Assert.Equal(new ArrLink("Sonarr", "http://s/series/serie"), One(TestData.Media(1), [Map(1, 500, 2, 400)], Empty, arr).ArrLink);
        Assert.Equal(new ArrLink("Radarr", "http://r/movie/77"), One(TestData.Media(1, "MOVIE"), [new(1, 0, [77], 0, 0, 0)], Empty, arr).ArrLink);
        Assert.Null(One(TestData.Media(1), [Map(1, 500, 2, 401)], Empty, arr).ArrLink);
    }

    [Fact]
    public void Special_is_not_requested_because_its_series_is()
        => Assert.Equal("missing", One(TestData.Media(1, "ONA", episodes: 4), [new(1, 500, [], 0, 400, 0, true)], Empty, Sonarr(new SonarrSeason(1, 0, 12, true))).State);

    [Fact]
    public void Film_in_radarr_is_requested()
    {
        MapEntry[] entries = [new(1, 0, [5], 0, 400, 1)];
        var film = TestData.Media(1, "MOVIE", episodes: 1);

        Assert.Equal("requested", One(film, entries, Empty, Radarr(5, true, false)).State);
        Assert.Equal("requested", One(film, entries, Empty, Radarr(5, false, true)).State);
        Assert.Equal("missing", One(film, entries, Empty, Radarr(5, false, false)).State);
        Assert.Equal("missing", One(film, entries, Empty, Radarr(6, true, false)).State);
        Assert.Equal("missing", One(film, entries, Empty, Sonarr(new SonarrSeason(1, 0, 12, true))).State); // the series is not the film
    }

    [Fact]
    public void Unmapped_film_is_found_in_radarr_by_title()
    {
        Media Film(string title, int year) => TestData.Media(1, "MOVIE") with { Title = new MediaTitle("Eiga: Hoshi no Uta!", title, null), StartDate = new FuzzyDate(year, 10, 1) };
        IReadOnlyDictionary<int, MapEntry> Find(Media media, ArrSnapshot arr) => Catalog.WithTitles([media], new Dictionary<int, MapEntry>(), arr);

        Assert.Equal([77], Find(Film("Song of Stars", 2026), Radarr(77, true, false, 2026, "Song  of Stars"))[1].TmdbMovies);
        Assert.Equal([77], Find(Film("x", 2026), Radarr(77, true, false, 2027, "Lied", "Eiga - Hoshi no Uta"))[1].TmdbMovies);
        Assert.Empty(Find(Film("Song of Stars", 2026), Radarr(77, true, false, 2009, "Song of Stars"))); // an older film of that name
        Assert.Empty(Find(Film("Song of Stars", 2026), Radarr(77, true, false, 2026, "Song of Stars 2")));
        Assert.Empty(Find(Film("Song of Stars", 2026) with { Format = "TV" }, Radarr(77, true, false, 2026, "Song of Stars")));
    }

    [Theory]
    [InlineData("MOVIE", 1, false)] // a side story film without a prequel link
    [InlineData("MOVIE", 1, true)]
    [InlineData("OVA", 2, false)]
    [InlineData("OVA", 2, true)]
    [InlineData("ONA", 4, true)]
    public void Extras_are_not_there_just_because_the_series_is(string format, int episodes, bool special)
    {
        var entry = new MapEntry(1, 500, [], special ? 1 : 0, 400, 0, special);

        Assert.Equal("missing", One(TestData.Media(1, format, episodes: episodes), [entry], With(TestData.Series(400, 500, (1, 12)))).State);
    }

    [Fact]
    public void Special_before_a_season_is_not_subtracted()
        => Assert.Equal(12, One(TestData.Media(2, prequels: 1), [new(1, 500, [], 0, 400, 0, true), Map(2, 500, 2, 400)], With(TestData.Series(400, 500, (2, 12))), null, TestData.Media(1, "ONA", episodes: 4)).Have);

    [Fact]
    public void Ova_with_its_own_season_is_found()
        => Assert.Equal("present", One(TestData.Media(1, "OVA", episodes: 2), [Map(1, 500, 1, 400)], With(TestData.Series(400, 500, (1, 2)))).State);

    [Fact]
    public void Series_there_but_season_missing_is_missing()
        => Assert.Equal("missing", One(TestData.Media(2, prequels: 1), [Map(1, 500, 1, 400), Map(2, 500, 2, 400)], With(TestData.Series(400, 500, (1, 12))), null, TestData.Media(1)).State);

    [Fact]
    public void Card_tells_that_the_series_is_there()
    {
        var library = With(TestData.Series(400, 500, (1, 12)));

        Assert.True(One(TestData.Media(1), [Map(1, 500, 1, 400)], library).InLibrary);
        Assert.True(One(TestData.Media(2, prequels: 1), [Map(1, 500, 1, 400)], library, null, TestData.Media(1)).InLibrary); // its new season is not
        Assert.True(One(TestData.Media(1, "SPECIAL"), [new(1, 500, [], 0, 400, 0, true)], library).InLibrary);
        Assert.False(One(TestData.Media(1), [Map(1, 501, 1, 401)], library).InLibrary);
        Assert.False(One(TestData.Media(1, "MOVIE"), [Map(1, 500, 1, 400)], library).InLibrary); // the series is not the film
    }

    [Fact]
    public void Running_season_shows_progress()
    {
        var card = One(TestData.Media(1, status: "RELEASING"), [Map(1, 500, 1, 400)], With(TestData.Series(400, 500, (1, 7))), Sonarr(new SonarrSeason(1, 7, 12, true)));

        Assert.Equal(("present", 7, 12), (card.State, card.Have, card.Total));
    }

    [Fact]
    public void Library_season_comes_from_tvdb_not_tmdb()
    {
        // TMDB keeps everything in season 1, TVDB (and so Sonarr and Jellyfin) has season 2
        var entry = new MapEntry(1, 500, [], 1, 400, 2);

        Assert.Equal("present", One(TestData.Media(1), [entry], With(TestData.Series(400, 500, (1, 12), (2, 12)))).State);
        Assert.Equal("missing", One(TestData.Media(1), [entry], With(TestData.Series(400, 500, (1, 12), (3, 12)))).State);
    }

    [Theory]
    [InlineData(12, "missing", 0)]
    [InlineData(15, "missing", 0)]
    [InlineData(24, "missing", 0)]
    [InlineData(27, "present", 3)]
    [InlineData(40, "present", 12)]
    public void Shared_season_subtracts_all_earlier_parts(int files, string state, int have)
    {
        var card = One(
            TestData.Media(3, prequels: 2),
            [Map(1, 500, 1, 400), Map(2, 500, 1, 400), Map(3, 500, 1, 400)],
            With(TestData.Series(400, 500, (1, files))),
            null,
            TestData.Media(1),
            TestData.Media(2, prequels: 1));

        Assert.Equal((state, have), (card.State, card.Have));
    }

    [Fact]
    public void Whole_anime_in_one_library_season()
    {
        // The list says season 2, but Jellyfin (like Sonarr) keeps 24 episodes in season 1
        MapEntry[] entries = [Map(1, 500, 1, 400), Map(2, 500, 2, 400)];
        var second = TestData.Media(2, prequels: 1);

        Assert.Equal(("present", 12), (One(second, entries, With(TestData.Series(400, 500, (1, 24))), null, TestData.Media(1)) is var c ? (c.State, c.Have) : default));
        Assert.Equal("missing", One(second, entries, With(TestData.Series(400, 500, (1, 24)))).State); // prequel unknown: do not guess
    }

    [Fact]
    public void Movie_in_library_is_present()
    {
        var movie = TestData.Media(1, "MOVIE", episodes: 1);

        Assert.Equal("present", One(movie, [new(1, 0, [5, 6], 0, 0, 0)], new([], [new(Guid.NewGuid(), 6)])).State);
    }

    [Fact]
    public void No_mapping_is_unmapped()
    {
        Assert.Equal("unmapped", One(TestData.Media(1), [], Empty).State);
        Assert.Equal("unmapped", One(TestData.Media(1), [TestData.Tvdb(1, 400, 1)], Empty).State); // Seerr needs TMDB
        Assert.Equal("present", One(TestData.Media(1), [TestData.Tvdb(1, 400, 1)], With(TestData.Series(400, 0, (1, 12)))).State);
    }

    [Fact]
    public void Card_carries_the_details()
    {
        var card = One(
            TestData.Media(1) with
            {
                Title = new("Dandadan", "Dan Da Dan", "ダンダダン"),
                Description = "Eins<br><br><br><br>Zwei &amp; <i>drei</i>",
                StartDate = new(2026, 10, 3),
                Studios = new([new("Science SARU")]),
                CoverImage = new(null, "https://img/l.jpg", "#fff"),
            },
            [],
            Empty);

        Assert.Equal("Dan Da Dan", card.Title);
        Assert.Equal("Dandadan", card.TitleRomaji);
        Assert.Equal("Eins\n\nZwei & drei", card.Description);
        Assert.Equal("2026-10-03", card.Start);
        Assert.Equal("Science SARU", card.Studio);
        Assert.Equal("https://img/l.jpg", card.Cover);
        Assert.Equal("2026-10", One(TestData.Media(1) with { StartDate = new(2026, 10, null) }, [], Empty).Start);
    }

    [Fact]
    public void View_has_key_and_label()
    {
        var view = Catalog.Build(Fall, [], new Dictionary<int, MapEntry>(), new Dictionary<int, Media>(), Empty, ArrSnapshot.Empty);

        Assert.Equal(("2026-FALL", "Fall 2026"), (view.Key, view.Label));
    }
}
