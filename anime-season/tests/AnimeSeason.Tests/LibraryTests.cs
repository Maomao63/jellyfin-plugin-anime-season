using Jellyfin.Plugin.AnimeSeason.Core;
using Xunit;

namespace AnimeSeason.Tests;

public class LibraryTests
{
    [Fact]
    public void Double_episode_file_counts_twice()
        => Assert.Equal(3, new LibrarySeason(Guid.NewGuid(), 1, [new(1, 2), new(3, null)]).Have);

    [Fact]
    public void Same_episode_twice_counts_once()
        => Assert.Equal(2, new LibrarySeason(Guid.NewGuid(), 1, [new(1, null), new(1, null), new(1, 2)]).Have);

    [Fact]
    public void Odd_range_counts_the_first_episode()
        => Assert.Equal(1, new LibrarySeason(Guid.NewGuid(), 1, [new(5, 3)]).Have);

    [Fact]
    public void Best_copy_wins()
    {
        var small = TestData.Series(400, 500, (1, 3));
        var full = TestData.Series(400, 500, (1, 12));
        var otherSeason = TestData.Series(400, 500, (2, 24));

        Assert.Same(full, new LibrarySnapshot([small, full, otherSeason], []).FindSeries(400, 0, 1));
    }

    [Fact]
    public void Finds_by_tmdb_when_tvdb_is_missing()
    {
        var series = TestData.Series(0, 500, (1, 12));

        Assert.Same(series, new LibrarySnapshot([series], []).FindSeries(400, 500, 1));
        Assert.Null(new LibrarySnapshot([series], []).FindSeries(400, 0, 1)); // 0 never matches 0
        Assert.Null(new LibrarySnapshot([TestData.Series(0, 0, (1, 12))], []).FindSeries(0, 0, 1));
    }

    [Fact]
    public void Season_zero_unknown_returns_series_with_most_files()
    {
        var one = TestData.Series(400, 0, (1, 12));
        var two = TestData.Series(400, 0, (1, 12), (2, 1));

        Assert.Same(two, new LibrarySnapshot([one, two], []).FindSeries(400, 0, 0));
    }

    [Fact]
    public void Finds_a_movie_by_any_id()
    {
        var movie = new LibraryMovie(Guid.NewGuid(), 7);

        Assert.Same(movie, new LibrarySnapshot([], [movie]).FindMovie([5, 7]));
        Assert.Null(new LibrarySnapshot([], [new LibraryMovie(Guid.NewGuid(), 0)]).FindMovie([0]));
    }
}
