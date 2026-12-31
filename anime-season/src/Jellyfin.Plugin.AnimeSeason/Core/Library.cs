namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>One file; it may hold several episodes (S01E01-E02).</summary>
public record EpisodeFile(int Number, int? NumberEnd);

/// <summary>A regular season with at least one file.</summary>
public record LibrarySeason(Guid Id, int Number, IReadOnlyList<EpisodeFile> Files)
{
    /// <summary>Gets the number of different episodes with a file.</summary>
    public int Have => Files
        .SelectMany(f => Enumerable.Range(f.Number, Math.Max(1, (f.NumberEnd ?? f.Number) - f.Number + 1)))
        .Distinct()
        .Count();
}

/// <summary>A series in Jellyfin; ids are 0 when unknown.</summary>
public record LibrarySeries(Guid Id, int TvdbId, int TmdbId, IReadOnlyList<LibrarySeason> Seasons)
{
    /// <summary>Gets the files of the specials (season 0).</summary>
    public IReadOnlyList<EpisodeFile> Specials { get; init; } = [];

    public LibrarySeason? Season(int number) => Seasons.FirstOrDefault(s => s.Number == number);
}

public record LibraryMovie(Guid Id, int TmdbId);

/// <summary>What one user can see in Jellyfin of the titles asked for.</summary>
public record LibrarySnapshot(IReadOnlyList<LibrarySeries> Series, IReadOnlyList<LibraryMovie> Movies)
{
    /// <summary>
    /// The series with this TVDB or TMDB id. With several copies (e.g. in two libraries) the one
    /// with the most episodes of the season wins, or of all seasons when season is 0.
    /// </summary>
    public LibrarySeries? FindSeries(int tvdbId, int tmdbId, int season)
        => Series
            .Where(s => (tvdbId > 0 && s.TvdbId == tvdbId) || (tmdbId > 0 && s.TmdbId == tmdbId))
            .OrderByDescending(s => s.Season(season)?.Have ?? 0)
            .ThenByDescending(s => s.Seasons.Sum(x => x.Have))
            .FirstOrDefault();

    public LibraryMovie? FindMovie(IEnumerable<int> tmdbIds)
    {
        var wanted = tmdbIds.Where(id => id > 0).ToHashSet();
        return Movies.FirstOrDefault(m => wanted.Contains(m.TmdbId));
    }
}

/// <summary>Looks titles up in Jellyfin.</summary>
public interface ILibraryIndex
{
    /// <summary>Loads the given titles as far as the user may see them; throws when the user is unknown.</summary>
    LibrarySnapshot Load(Guid userId, IReadOnlySet<int> tvdbIds, IReadOnlySet<int> tmdbTvIds, IReadOnlySet<int> tmdbMovieIds);
}
