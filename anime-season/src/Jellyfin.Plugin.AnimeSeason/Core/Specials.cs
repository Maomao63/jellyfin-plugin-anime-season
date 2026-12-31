namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>
/// The episodes of season 0 that are one anime. From: the first one. Total: how many AniList
/// counts, 0 when unknown. Files: those with a file. Missing: the listed ones without. Wanted: some
/// are missing, and Sonarr looks for all of them.
/// </summary>
public record SpecialEpisodes(int From, int Total, int Files, int Missing, bool Wanted);

/// <summary>TheTVDB, and so Sonarr, keeps every special of a series in season 0.</summary>
public static class Specials
{
    private const int SameStartDays = 2;

    /// <summary>
    /// They start where the mapping list says, else on the anime's start day. The list often names
    /// no place, so without one the day alone counts. Null when neither tells.
    /// </summary>
    public static SpecialEpisodes? Find(Media media, int offset, SonarrSeries series, IReadOnlyList<SonarrEpisode> episodes)
    {
        var specials = episodes.Where(e => e is { SeasonNumber: 0, EpisodeNumber: > 0 }).DistinctBy(e => e.EpisodeNumber).ToDictionary(e => e.EpisodeNumber);
        int? Days(SonarrEpisode e) => TitleMatch.DaysApart(media.StartDate, e.AirDate);
        var byDay = specials.Values.Where(e => Days(e) <= SameStartDays).OrderBy(Days).ThenBy(e => e.EpisodeNumber).FirstOrDefault();
        var listed = offset > 0 ? specials.GetValueOrDefault(offset + 1) : null;
        var first = listed is not null && (byDay is null || Days(listed) is null or <= SameStartDays) ? listed : byDay;
        if (first is null)
        {
            return null;
        }

        var total = media.Episodes ?? 0;
        var own = Enumerable.Range(first.EpisodeNumber, Math.Max(1, total)).Select(n => specials.GetValueOrDefault(n)).OfType<SonarrEpisode>().ToList();
        var missing = own.Where(e => !e.HasFile).ToList();
        return new SpecialEpisodes(first.EpisodeNumber, total, own.Count - missing.Count, missing.Count, series.Monitored && missing.Count > 0 && missing.All(e => e.Monitored));
    }

    /// <summary>How many of its episodes Jellyfin has, which numbers them like Sonarr.</summary>
    public static int InLibrary(Media media, MapEntry entry, SpecialEpisodes? found, LibrarySnapshot library)
    {
        var from = found?.From ?? (entry.TvdbOffset > 0 ? entry.TvdbOffset + 1 : 0);
        return from == 0 ? 0 : library.Series
            .Where(s => s.TvdbId == entry.TvdbId || (s.TvdbId == 0 && entry.TmdbTv > 0 && s.TmdbId == entry.TmdbTv))
            .Select(s => s.Specials
                .SelectMany(f => Enumerable.Range(f.Number, Math.Max(1, (f.NumberEnd ?? f.Number) - f.Number + 1)))
                .Distinct()
                .Count(n => n >= from && n < from + Math.Max(1, media.Episodes ?? 0)))
            .DefaultIfEmpty(0)
            .Max();
    }
}
