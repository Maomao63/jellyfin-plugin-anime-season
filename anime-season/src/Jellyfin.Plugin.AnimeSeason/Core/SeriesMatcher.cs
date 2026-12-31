namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>
/// Finds the series and season of an anime on TheTVDB through Sonarr. Cards and dialog both use it,
/// so they never disagree. It only reads.
/// </summary>
public class SeriesMatcher
{
    private const int SearchTitles = 4;
    private const int SameStartDays = 2;

    private readonly AniListClient _aniList;
    private readonly SonarrClient _sonarr;

    public SeriesMatcher(AniListClient aniList, SonarrClient sonarr)
    {
        _aniList = aniList;
        _sonarr = sonarr;
    }

    public static bool IsSpecial(Media media, SonarrSeries series, IReadOnlyDictionary<int, MapEntry> entries)
        => entries.GetValueOrDefault(media.Id) is { } own && (own.Special ? own.TvdbId : own.SpecialOf) == series.TvdbId;

    /// <summary>The anime's season on TheTVDB as far as it is certain, else 0. The series may not have it yet.</summary>
    public static int OwnSeason(Media media, SonarrSeries series, IReadOnlyDictionary<int, MapEntry> entries)
        => entries.GetValueOrDefault(media.Id) is { Special: false, TvdbSeason: > 0 } own && own.TvdbId == series.TvdbId ? own.TvdbSeason
            : TitleMatch.Fits(media, series) ? 1 // the title's own start is what matched
            : 0;

    public async Task<SonarrSeries?> ByIdAsync(SonarrConnection sonarr, int tvdbId, IReadOnlyDictionary<int, SonarrSeries> library, CancellationToken cancellationToken)
        => library.GetValueOrDefault(tvdbId) ?? (await _sonarr.LookupAsync(sonarr, tvdbId, cancellationToken).ConfigureAwait(false) is { } hit ? hit with { Id = 0 } : null);

    private async Task<SonarrSeries?> ByTitleAsync(SonarrConnection sonarr, Media media, IReadOnlyDictionary<int, SonarrSeries> library, CancellationToken cancellationToken)
    {
        if (TitleMatch.Best(media, library.Values) is { } known)
        {
            return known;
        }

        foreach (var query in TitleMatch.Queries(media, SearchTitles))
        {
            var hits = await _sonarr.LookupAsync(sonarr, query, cancellationToken).ConfigureAwait(false);
            if (TitleMatch.Best(media, hits) is { } hit)
            {
                // Sonarr's search often knows more names and dates than its own copy of the series
                return library.GetValueOrDefault(hit.TvdbId) is not { } own ? hit with { Id = 0 } : own with
                {
                    AltTitles = own.AltTitles.Append(hit.Title).Concat(hit.AltTitles).Distinct().ToList(),
                    FirstAired = own.FirstAired.Length > 0 ? own.FirstAired : hit.FirstAired,
                    Year = own.Year > 0 ? own.Year : hit.Year,
                    Genres = own.Genres.Count > 0 ? own.Genres : hit.Genres,
                };
            }
        }

        return null;
    }

    /// <summary>Only a certain match counts; without one the user picks from Sonarr's search.</summary>
    public async Task<SonarrSeries?> FindSeriesAsync(
        SonarrConnection sonarr,
        Media media,
        IReadOnlyDictionary<int, SonarrSeries> library,
        IReadOnlyDictionary<int, MapEntry> entries,
        CancellationToken cancellationToken)
    {
        // The list also names ids that no longer exist, so every step may come back empty
        if (entries.GetValueOrDefault(media.Id) is { TvdbId: > 0 } own
            && await ByIdAsync(sonarr, own.TvdbId, library, cancellationToken).ConfigureAwait(false) is { } listed)
        {
            return listed;
        }

        var before = Targets.Tvdb(media, entries)?.TvdbId ?? 0;
        if (library.TryGetValue(before, out var continued)
            && ProvenSeason(media, await _sonarr.EpisodesAsync(sonarr, continued.Id, cancellationToken).ConfigureAwait(false)) > 0)
        {
            return continued;
        }

        // A spin-off may be a series of its own
        if (await ByTitleAsync(sonarr, media, library, cancellationToken).ConfigureAwait(false) is { } titled)
        {
            return titled;
        }

        if (before > 0 && await ByIdAsync(sonarr, before, library, cancellationToken).ConfigureAwait(false) is { } series)
        {
            return series;
        }

        // A sequel belongs to the series of its first season
        if (await RootAsync(media, entries, cancellationToken).ConfigureAwait(false) is not { } root)
        {
            return null;
        }

        return entries.GetValueOrDefault(root.Id) is { TvdbId: > 0 } first
            && await ByIdAsync(sonarr, first.TvdbId, library, cancellationToken).ConfigureAwait(false) is { } started
            ? started
            : await ByTitleAsync(sonarr, root, library, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The first part of a sequel, or the first one back that the list knows.</summary>
    private async Task<Media?> RootAsync(Media media, IReadOnlyDictionary<int, MapEntry> entries, CancellationToken cancellationToken)
    {
        var all = await _aniList.WithPrequelsAsync([media], cancellationToken).ConfigureAwait(false);
        var seen = new HashSet<int> { media.Id };
        var current = media;
        while (current.Prequels().Select(p => all.GetValueOrDefault(p.Id)).FirstOrDefault(p => p is not null && p.Format != "MOVIE" && seen.Add(p.Id)) is { } earlier)
        {
            current = earlier;
            if (entries.GetValueOrDefault(current.Id) is { TvdbId: > 0 })
            {
                break;
            }
        }

        return current == media ? null : current;
    }

    /// <summary>The season of the episode that airs on the anime's start day, else 0.</summary>
    private static int ProvenSeason(Media media, IReadOnlyList<SonarrEpisode> episodes)
        => episodes
            .Where(e => e.SeasonNumber > 0)
            .Select(e => (e.SeasonNumber, Days: TitleMatch.DaysApart(media.StartDate, e.AirDate)))
            .Where(e => e.Days <= SameStartDays)
            .OrderBy(e => e.Days)
            .Select(e => e.SeasonNumber)
            .FirstOrDefault();

    public async Task<(int Season, bool Guessed)> SeasonOfAsync(SonarrConnection sonarr, Media media, SonarrSeries series, IReadOnlyDictionary<int, MapEntry> entries, CancellationToken cancellationToken)
    {
        if (OwnSeason(media, series, entries) is > 0 and var own)
        {
            return (series.Season(own) is null ? 0 : own, false);
        }

        if (series.Id > 0 && ProvenSeason(media, await _sonarr.EpisodesAsync(sonarr, series.Id, cancellationToken).ConfigureAwait(false)) is > 0 and var proven)
        {
            return (proven, false);
        }

        return Targets.Tvdb(media, entries) is var (id, next) && id == series.TvdbId && series.Season(next) is not null ? (next, true) : (0, false);
    }
}
