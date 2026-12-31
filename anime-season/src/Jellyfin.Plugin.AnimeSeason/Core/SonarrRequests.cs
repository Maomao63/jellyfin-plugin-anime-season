using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>What direct requests need from the settings. The profile and folder are for new series.</summary>
public record DirectSettings(SonarrConnection Sonarr, int ProfileId, string RootFolder, bool Search);

/// <summary>A series for the dialog; the link is null for users who do not manage the server.</summary>
public record SeriesInfo(int TvdbId, string Title, int Year, string Overview, bool InSonarr, string? Url);

public record SeasonInfo(int Number, int Files, int Total, bool Monitored);

/// <summary>
/// The series an anime belongs to; Series is null without a certain match. Season is the anime's
/// season or 0, Guessed when it was only counted on from the part before. Missing: TheTVDB does not
/// seem to list the season yet. Special: it is filed under the specials, which are not requested.
/// </summary>
public record SeriesMatch(SeriesInfo? Series, IReadOnlyList<SeasonInfo> Seasons, int Season, bool Guessed, bool Missing, bool Special = false);

/// <summary>Link: only remember which series and season the anime is, without changing Sonarr.</summary>
public record DirectInput(
    [property: JsonPropertyName("aniListId")] int AniListId,
    [property: JsonPropertyName("tvdbId")] int TvdbId,
    [property: JsonPropertyName("seasons")] IReadOnlyList<int>? Seasons,
    [property: JsonPropertyName("link")] bool Link);

/// <summary>
/// Requests series straight in Sonarr, with TheTVDB's seasons. Seerr works with TMDB, which lists
/// new anime later and often counts seasons and episodes differently.
/// </summary>
public class SonarrRequests
{
    private const int SearchTitles = 4;
    private const int SameStartDays = 2;

    private readonly AniListClient _aniList;
    private readonly MappingStore _mapping;
    private readonly SonarrClient _sonarr;
    private readonly PickStore _picks;
    private readonly Func<DirectSettings?> _settings;
    private readonly TimeProvider _time;

    // Sonarr takes a series back as a whole, so two changes must not overlap
    private readonly SemaphoreSlim _gate = new(1, 1);

    public SonarrRequests(AniListClient aniList, MappingStore mapping, SonarrClient sonarr, PickStore picks, Func<DirectSettings?> settings, TimeProvider time)
    {
        _aniList = aniList;
        _mapping = mapping;
        _sonarr = sonarr;
        _picks = picks;
        _settings = settings;
        _time = time;
    }

    private DirectSettings Settings => _settings() ?? throw new ServiceException("Requests through Sonarr are not set up.");

    /// <summary>The series and seasons for an anime: the picked one, else the certain match.</summary>
    public async Task<SeriesMatch> MatchAsync(int aniListId, int tvdbId, CancellationToken cancellationToken)
    {
        var sonarr = Settings.Sonarr;
        var media = await FindMediaAsync(aniListId, cancellationToken).ConfigureAwait(false);
        var library = await _sonarr.SeriesAsync(sonarr.BaseUrl, sonarr.ApiKey, cancellationToken).ConfigureAwait(false);
        var entries = await EntriesAsync(cancellationToken).ConfigureAwait(false);
        SonarrSeries? series;
        try
        {
            series = tvdbId > 0
                ? await ByIdAsync(sonarr, tvdbId, library, cancellationToken).ConfigureAwait(false)
                : await FindSeriesAsync(sonarr, media, library, entries, cancellationToken).ConfigureAwait(false);
        }
        catch (ServiceException) when (tvdbId <= 0)
        {
            series = null; // Sonarr itself just answered, so the search by hand can still work
        }

        if (series is null)
        {
            return new SeriesMatch(null, [], 0, false, false);
        }

        var known = library.ContainsKey(series.TvdbId);
        if (IsSpecial(media, series, entries))
        {
            return new SeriesMatch(Info(series, known), [], 0, false, false, true);
        }

        var (season, guessed) = await SeasonOfAsync(sonarr, media, series, entries, cancellationToken).ConfigureAwait(false);
        return new SeriesMatch(
            Info(series, known),
            series.Seasons.Select(s => new SeasonInfo(s.Number, known ? s.FileCount : 0, known ? s.TotalCount : 0, known && s.Whole)).ToList(),
            season,
            guessed,
            season == 0 && (media.Prequels().Count > 0 || OwnSeason(media, series, entries) > 0));
    }

    public async Task<IReadOnlyList<SeriesInfo>> SearchAsync(string query, CancellationToken cancellationToken)
        => (await _sonarr.LookupAsync(Settings.Sonarr, query, cancellationToken).ConfigureAwait(false))
            .Take(12)
            .Select(s => Info(s, s.Id > 0))
            .ToList();

    /// <summary>
    /// Adds the series, or switches the picked seasons of one Sonarr has on. Not cancellable on
    /// purpose: closing the page must not leave a change half done.
    /// </summary>
    public async Task<RequestOutcome> SubmitAsync(DirectInput input)
    {
        var seasons = (input.Seasons ?? []).Distinct().Order().ToList();
        if (input.TvdbId <= 0 || seasons.Count == 0 || seasons[0] < 1 || (input.Link && seasons.Count > 1))
        {
            return new RequestOutcome(false, "The request is incomplete.");
        }

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await RequestAsync(Settings, input, seasons).ConfigureAwait(false);
        }
        catch (ServiceException ex)
        {
            return new RequestOutcome(false, ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static SeriesInfo Info(SonarrSeries series, bool known)
        => new(series.TvdbId, series.Title, series.Year, series.Overview, known, known && series.Url.Length > 0 ? series.Url : null);

    private static bool IsSpecial(Media media, SonarrSeries series, IReadOnlyDictionary<int, MapEntry> entries)
        => entries.GetValueOrDefault(media.Id) is { Special: true } own && own.TvdbId == series.TvdbId;

    /// <summary>The anime's season on TheTVDB as far as it is certain, else 0. The series may not have it yet.</summary>
    private static int OwnSeason(Media media, SonarrSeries series, IReadOnlyDictionary<int, MapEntry> entries)
        => entries.GetValueOrDefault(media.Id) is { Special: false, TvdbSeason: > 0 } own && own.TvdbId == series.TvdbId ? own.TvdbSeason
            : TitleMatch.Fits(media, series) ? 1 // the title's own start is what matched
            : 0;

    private async Task<IReadOnlyDictionary<int, MapEntry>> EntriesAsync(CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<int, MapEntry> entries = new Dictionary<int, MapEntry>();
        try
        {
            entries = await _mapping.EntriesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ServiceException)
        {
            // titles still work
        }

        return _picks.Apply(entries);
    }

    private async Task<Media> FindMediaAsync(int aniListId, CancellationToken cancellationToken)
    {
        var current = Season.Of(_time.GetUtcNow().LocalDateTime);
        foreach (var season in new[] { current, current.Next() })
        {
            var hit = (await _aniList.SeasonAsync(season, cancellationToken).ConfigureAwait(false)).FirstOrDefault(m => m.Id == aniListId);
            if (hit is not null && hit.Format != "MOVIE")
            {
                return hit;
            }
        }

        throw new ServiceException("This title is no longer on the page. Please reload it.");
    }

    private async Task<SonarrSeries?> ByIdAsync(SonarrConnection sonarr, int tvdbId, IReadOnlyDictionary<int, SonarrSeries> library, CancellationToken cancellationToken)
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
                return await ByIdAsync(sonarr, hit.TvdbId, library, cancellationToken).ConfigureAwait(false);
            }
        }

        return null;
    }

    /// <summary>Only a certain match counts; without one the user picks from Sonarr's search.</summary>
    private async Task<SonarrSeries?> FindSeriesAsync(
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

    private async Task<(int Season, bool Guessed)> SeasonOfAsync(SonarrConnection sonarr, Media media, SonarrSeries series, IReadOnlyDictionary<int, MapEntry> entries, CancellationToken cancellationToken)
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

    private async Task<RequestOutcome> RequestAsync(DirectSettings settings, DirectInput input, List<int> seasons)
    {
        var none = CancellationToken.None;
        var sonarr = settings.Sonarr;
        var media = await FindMediaAsync(input.AniListId, none).ConfigureAwait(false);
        var library = await _sonarr.SeriesAsync(sonarr.BaseUrl, sonarr.ApiKey, none).ConfigureAwait(false);
        if (await ByIdAsync(sonarr, input.TvdbId, library, none).ConfigureAwait(false) is not { } series)
        {
            return new RequestOutcome(false, "TheTVDB does not list this series any more.");
        }

        if (seasons.Any(n => series.Season(n) is null))
        {
            return new RequestOutcome(false, "TheTVDB does not list this season yet, so nothing was requested.");
        }

        if (input.Link)
        {
            _picks.Set(media.Id, new Pick(series.TvdbId, seasons[0]));
            return new RequestOutcome(true, "Match saved.");
        }

        var entries = await EntriesAsync(none).ConfigureAwait(false);
        if (IsSpecial(media, series, entries))
        {
            return new RequestOutcome(false, "This is a special, which Sonarr keeps outside the regular seasons. Please add it in Sonarr by hand.");
        }

        var known = library.ContainsKey(series.TvdbId);
        var off = seasons.Select(n => series.Season(n)!).Where(s => !known || !s.Whole).ToList();
        if (off.Count == 0)
        {
            return new RequestOutcome(false, "This is already monitored in Sonarr. Nothing was changed.");
        }

        var message = "Added to Sonarr.";
        if (known)
        {
            await SwitchOnAsync(sonarr, series, seasons).ConfigureAwait(false);
            message = "Season switched on in Sonarr.";
            foreach (var season in off.Where(s => settings.Search && !(s.TotalCount > 0 && s.FileCount >= s.TotalCount)))
            {
                try
                {
                    await _sonarr.SearchSeasonAsync(sonarr, series.Id, season.Number, none).ConfigureAwait(false);
                }
                catch (ServiceException)
                {
                    message = "The season is monitored, but Sonarr did not start the search. Please start it there.";
                }
            }
        }
        else
        {
            await _sonarr.AddAsync(sonarr, new SonarrAdd(series.TvdbId, settings.ProfileId, settings.RootFolder, seasons, settings.Search), none).ConfigureAwait(false);
        }

        await RememberAsync(sonarr, media, series, entries, seasons).ConfigureAwait(false);
        return new RequestOutcome(true, message);
    }

    private async Task SwitchOnAsync(SonarrConnection sonarr, SonarrSeries series, List<int> seasons)
    {
        if (!series.Monitored)
        {
            // Episodes monitored one by one elsewhere did nothing so far and must not wake up with the series
            var others = (await _sonarr.EpisodesAsync(sonarr, series.Id, CancellationToken.None).ConfigureAwait(false))
                .Where(e => e.Monitored && !seasons.Contains(e.SeasonNumber))
                .Select(e => e.Id)
                .ToList();
            if (others.Count > 0)
            {
                await _sonarr.MonitorEpisodesAsync(sonarr, others, false, CancellationToken.None).ConfigureAwait(false);
            }
        }

        await _sonarr.MonitorSeasonsAsync(sonarr, series.Id, seasons, CancellationToken.None).ConfigureAwait(false);

        // Sonarr passes a season's switch on to its episodes only when the switch changes
        var left = (await _sonarr.EpisodesAsync(sonarr, series.Id, CancellationToken.None).ConfigureAwait(false))
            .Where(e => !e.Monitored && seasons.Contains(e.SeasonNumber))
            .Select(e => e.Id)
            .ToList();
        if (left.Count > 0)
        {
            await _sonarr.MonitorEpisodesAsync(sonarr, left, true, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Keeps which series somebody requested for an anime. The requested seasons say which one the
    /// anime is only when that is not known better: one may also request an earlier season.
    /// </summary>
    private async Task RememberAsync(SonarrConnection sonarr, Media media, SonarrSeries series, IReadOnlyDictionary<int, MapEntry> entries, List<int> seasons)
    {
        try
        {
            var own = entries.GetValueOrDefault(media.Id);
            var same = own?.TvdbId == series.TvdbId;
            var (season, guessed) = await SeasonOfAsync(sonarr, media, series, entries, CancellationToken.None).ConfigureAwait(false);
            if (guessed && !seasons.Contains(season))
            {
                return;
            }

            // For a sequel, season 1 is most likely an earlier part, and so is any season while the
            // one that should come next is not listed yet
            var waiting = Targets.Tvdb(media, entries) is var (id, next) && id == series.TvdbId && next > 0 && series.Season(next) is null;
            var sequel = media.Prequels().Count > 0;
            if (season == 0 && seasons.Count == 1 && !waiting && !(sequel && seasons[0] == 1))
            {
                season = seasons[0];
            }

            if (season > 0 && !(same && own!.TvdbSeason > 0))
            {
                _picks.Set(media.Id, new Pick(series.TvdbId, season));
            }
        }
        catch (Exception ex) when (ex is ServiceException or IOException or UnauthorizedAccessException)
        {
            // The request itself went through; only the memory is missing
        }
    }
}
