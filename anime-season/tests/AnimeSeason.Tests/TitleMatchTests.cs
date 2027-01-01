using Jellyfin.Plugin.AnimeSeason.Core;
using Xunit;

namespace AnimeSeason.Tests;

public class TitleMatchTests
{
    private static readonly Media Reaper = new()
    {
        Id = 5,
        Format = "TV",
        Title = new MediaTitle("Mera×Death: Shinigami to Boku no Ijou na Koi", null, "メラ×デス 死神と僕の異常な恋"),
        StartDate = new FuzzyDate(2027, 1, 5),
    };

    private static SonarrSeries Show(int id, string title, string aired, params string[] genres)
        => new(id, title, [new SonarrSeason(1, 0, 0)], aired.Length > 0 ? int.Parse(aired[..4]) : 0) { FirstAired = aired, Genres = genres };

    private static Media Titled(string title, int year, int month, int day, params int[] prequels)
        => TestData.Media(1, prequels: prequels) with { Title = new MediaTitle(title, null, null), StartDate = new FuzzyDate(year, month, day) };

    [Fact]
    public void Same_start_and_head_match_despite_another_subtitle()
        => Assert.Equal(2, TitleMatch.Best(Reaper, [Show(1, "Manner of Death", "2020-11-30", "Crime"), Show(2, "Mera × Death: The Strange Love", "2027-01-05", "Animation")])?.TvdbId);

    [Fact]
    public void Two_equal_hits_are_no_match()
        => Assert.Null(TitleMatch.Best(Titled("Wound", 2027, 1, 5), [Show(1, "Wound", "2027-01-05", "Animation"), Show(2, "Wound", "2027-01-05", "Animation")]));

    [Fact]
    public void Of_double_entries_the_animated_one_counts()
        => Assert.Equal(2, TitleMatch.Best(Titled("Wound", 2027, 1, 5), [Show(1, "Wound", "2027-01-05"), Show(2, "Wound", "2027-01-05", "Animation")])?.TvdbId);

    [Fact]
    public void Live_action_namesake_is_no_match()
        => Assert.Null(TitleMatch.Best(Titled("Wound", 2027, 1, 5), [Show(1, "Wound", "2026-06-01", "Drama")]));

    [Theory]
    [InlineData("Wound & Bandage", "Wound and Bandage (2027)", "2027-01-05", true)] // spelling
    [InlineData("Wound and Bandage", "Wound and Bandage: A Long Subtitle", "2027-01-06", true)] // subtitle, same start
    [InlineData("Wound and Bandage", "Wound and Bandage: A Long Subtitle", "2026-01-05", false)] // subtitle, other start
    [InlineData("Wound and Bandage", "Wound and Bandage Mini", "2027-01-05", false)] // by-product
    [InlineData("Wound and Bandage", "Wound and Bandage", "2020-01-05", false)] // other year
    [InlineData("Wound and Bandage", "Wound and Bandage", "", true)] // not dated yet
    public void Rates_titles(string own, string other, string aired, bool fits)
        => Assert.Equal(fits, TitleMatch.Fits(Titled(own, 2027, 1, 5), Show(1, other, aired)));

    [Fact]
    public void Earlier_season_is_no_match_for_a_sequel()
    {
        Assert.False(TitleMatch.Fits(Titled("Wound", 2027, 1, 5, 9), Show(1, "Wound", "2026-12-01")));
        Assert.True(TitleMatch.Fits(Titled("Wound", 2027, 1, 5), Show(1, "Wound", "2026-12-01")));
    }

    [Fact]
    public void Searches_the_native_title_first_and_each_title_once()
        => Assert.Equal(["メラ×デス 死神と僕の異常な恋", "Mera×Death: Shinigami to Boku no Ijou na Koi", "x"], TitleMatch.Queries(Reaper with { Synonyms = ["mera death shinigami to boku no ijou na koi", "x"] }, 4));

    /// <summary>Every title without a known match is compared with the whole library.</summary>
    [Fact]
    public void Large_library_is_compared_quickly()
    {
        var library = Enumerable.Range(0, 1100).Select(i => Show(i + 1, $"Anime Title {i}", "2020-01-05", "Animation") with
        {
            AltTitles = Enumerable.Range(0, 15).Select(k => $"別のタイトル Another Lång Title {i} {k}").ToList(),
        }).ToList();
        var anime = Enumerable.Range(0, 100).Select(i => Titled($"Unknown Title {i}", 2027, 1, 5) with { Synonyms = [$"知らない {i}", $"Synonym {i}", $"Other {i}"] }).ToList();

        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.All(anime, a => Assert.Null(TitleMatch.Best(a, library)));
        TestContext.Current.TestOutputHelper?.WriteLine($"{clock.ElapsedMilliseconds} ms");
        Assert.InRange(clock.ElapsedMilliseconds, 0, 3000);

        Assert.Equal(8, TitleMatch.Best(Titled("Anime Title 7", 2020, 1, 5), library)?.TvdbId);
    }
}
