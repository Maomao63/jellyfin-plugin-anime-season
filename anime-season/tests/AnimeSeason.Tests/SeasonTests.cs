using Jellyfin.Plugin.AnimeSeason.Core;
using Xunit;

namespace AnimeSeason.Tests;

public class SeasonTests
{
    [Theory]
    [InlineData("2026-12-13", "Fall 2026", "Winter 2027")]
    [InlineData("2027-01-01", "Winter 2027", "Spring 2027")]
    [InlineData("2027-06-30", "Spring 2027", "Summer 2027")]
    [InlineData("2027-07-01", "Summer 2027", "Fall 2027")]
    public void Season_of_a_date(string date, string current, string next)
    {
        var season = Season.Of(DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(current, season.Label);
        Assert.Equal(next, season.Next().Label);
        Assert.Equal(season, season.Next().Previous());
    }

    [Fact]
    public void Previous_of_winter_is_fall_of_last_year()
        => Assert.Equal(new Season("FALL", 2026), new Season("WINTER", 2027).Previous());

    [Fact]
    public void Order_and_key()
    {
        Assert.True(new Season("FALL", 2026).IsBefore(new Season("WINTER", 2027)));
        Assert.False(new Season("FALL", 2026).IsBefore(new Season("FALL", 2026)));
        Assert.False(new Season("FALL", 2026).IsBefore(new Season("SPRING", 2026)));
        Assert.Equal("2026-FALL", new Season("FALL", 2026).Key);
    }

    // Start (y,m,d), end (y,m,d), expected
    [Theory]
    [InlineData(0, 0, 0, 2027, 2, 10, "2027-WINTER")]
    [InlineData(2026, 10, 20, 2026, 10, 20, "2026-FALL")] // all episodes at once in the first weeks
    [InlineData(2026, 7, 9, 2026, 10, 1, "2026-SUMMER")] // finale ran over into the next season
    [InlineData(2026, 7, 9, 2026, 10, 25, "2026-FALL")]
    [InlineData(2025, 10, 9, 2026, 1, 3, "2025-FALL")]
    [InlineData(2025, 10, 9, 2026, 1, 0, "2026-WINTER")] // day unknown
    [InlineData(2025, 10, 9, 2026, 0, 0, null)]
    [InlineData(2025, 10, 9, 0, 0, 0, null)]
    public void End_season(int sy, int sm, int sd, int ey, int em, int ed, string? expected)
    {
        var media = new Media { StartDate = new FuzzyDate(sy, sm, sd), EndDate = new FuzzyDate(ey, em, ed) };

        Assert.Equal(expected, media.EndSeason()?.Key);
    }

    [Fact]
    public void Start_season_needs_a_month()
    {
        Assert.Equal("2026-FALL", new Media { StartDate = new FuzzyDate(2026, 11, null) }.StartSeason()?.Key);
        Assert.Null(new Media { StartDate = new FuzzyDate(2026, null, null) }.StartSeason());
    }
}
