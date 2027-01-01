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
/// seem to list the season yet. Special: it is filed under the specials, which are not requested; SpecialEpisodes says which ones, if Sonarr has the series.
/// </summary>
public record SeriesMatch(SeriesInfo? Series, IReadOnlyList<SeasonInfo> Seasons, int Season, bool Guessed, bool Missing, bool Special = false, SpecialEpisodes? SpecialEpisodes = null)
{
    /// <summary>Gets a value indicating whether the season is missing, but Sonarr takes it by itself once it is listed.</summary>
    public bool Taken { get; init; }

    /// <summary>Gets a value indicating whether Sonarr would do so if it monitored new seasons of the series.</summary>
    public bool CanTake { get; init; }
}

/// <summary>
/// Link: only remember which series and season the anime is, without changing Sonarr. Season 0 leads
/// a special back to its own series. NewSeasons, without seasons: let Sonarr monitor the seasons of
/// a series it has that TheTVDB does not list yet.
/// </summary>
public record DirectInput(
    [property: JsonPropertyName("aniListId")] int AniListId,
    [property: JsonPropertyName("tvdbId")] int TvdbId,
    [property: JsonPropertyName("seasons")] IReadOnlyList<int>? Seasons,
    [property: JsonPropertyName("link")] bool Link,
    [property: JsonPropertyName("newSeasons")] bool NewSeasons = false);

/// <summary>Action: add, remove or check; check without an id looks at the whole queue. Not: series the user has turned down for the anime.</summary>
public record QueueInput(
    [property: JsonPropertyName("action")] string? Action,
    [property: JsonPropertyName("aniListId")] int AniListId,
    [property: JsonPropertyName("tvdbId")] int TvdbId = 0,
    [property: JsonPropertyName("not")] IReadOnlyList<int>? Not = null);

/// <summary>
/// Requests series straight in Sonarr, with TheTVDB's seasons. Seerr works with TMDB, which lists
/// new anime later and often counts seasons and episodes differently.
/// </summary>
public class SonarrRequests
{
    private readonly AniListClient _aniList;
    private readonly MappingStore _mapping;
    private readonly SonarrClient _sonarr;
    private readonly PickStore _picks;
    private readonly SeriesMatcher _matcher;
    private readonly AutoMatches _matches;
    private readonly Func<DirectSettings?> _settings;
    private readonly TimeProvider _time;

    // Sonarr takes a series back as a whole, so two changes must not overlap
    private readonly SemaphoreSlim _gate = new(1, 1);

    public SonarrRequests(AniListClient aniList, MappingStore mapping, SonarrClient sonarr, SeriesMatcher matcher, AutoMatches matches, PickStore picks, Func<DirectSettings?> settings, TimeProvider time)
    {
        _aniList = aniList;
        _mapping = mapping;
        _sonarr = sonarr;
        _picks = picks;
        _matcher = matcher;
        _matches = matches;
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
                ? await _matcher.ByIdAsync(sonarr, tvdbId, library, cancellationToken).ConfigureAwait(false)
                : await _matcher.FindSeriesAsync(sonarr, media, library, entries, cancellationToken).ConfigureAwait(false);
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
        if (SeriesMatcher.IsSpecial(media, series, entries))
        {
            return new SeriesMatch(Info(series, known), [], 0, false, false, true, known ? await SpecialEpisodesAsync(sonarr, media, series, entries, cancellationToken).ConfigureAwait(false) : null);
        }

        var (season, guessed) = await _matcher.SeasonOfAsync(sonarr, media, series, entries, cancellationToken).ConfigureAwait(false);
        var missing = season == 0 && (media.Prequels().Count > 0 || SeriesMatcher.OwnSeason(media, series, entries) > 0);
        var waits = known && missing && Takes(media, series, entries);
        return new SeriesMatch(
            Info(series, known),
            series.Seasons.Select(s => new SeasonInfo(s.Number, known ? s.FileCount : 0, known ? s.TotalCount : 0, known && s.Whole)).ToList(),
            season,
            guessed,
            missing)
        {
            Taken = waits && series.TakesNewSeasons,
            CanTake = waits && !series.TakesNewSeasons,
        };
    }

    /// <summary>
    /// Whether Sonarr takes the anime's season once it is listed, provided it monitors new ones. An
    /// unknown season may also be a listed one, so then all of them must be on.
    /// </summary>
    private static bool Takes(Media media, SonarrSeries series, IReadOnlyDictionary<int, MapEntry> entries)
        => series.Monitored && FinishRules.IsSeries(media)
            && ((Targets.Tvdb(media, entries) is var (id, next) && id == series.TvdbId && next > 0 && series.Season(next) is null) || series.Seasons.All(s => s.Whole));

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
        if (input.TvdbId <= 0 || (seasons.Count == 0) != input.NewSeasons || (input.Link && seasons.Count != 1) || seasons.Any(n => n < (input.Link ? 0 : 1)))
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

    /// <summary>The anime on the page with this id; for the queue.</summary>
    public Task<Media> OnPageAsync(int aniListId, CancellationToken cancellationToken) => FindMediaAsync(aniListId, cancellationToken);

    /// <summary>Looks for a queued anime on TheTVDB and requests it when its series and season are certain.</summary>
    public async Task<QueueResult> CheckQueuedAsync(QueueEntry entry, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await CheckAsync(Settings, entry, cancellationToken).ConfigureAwait(false);
        }
        catch (ServiceException ex)
        {
            return new QueueResult(QueueState.Failed, ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<QueueResult> CheckAsync(DirectSettings settings, QueueEntry entry, CancellationToken cancellationToken)
    {
        var sonarr = settings.Sonarr;
        var media = await AnywhereAsync(entry.AniListId, cancellationToken).ConfigureAwait(false);
        var library = await _sonarr.SeriesAsync(sonarr.BaseUrl, sonarr.ApiKey, cancellationToken).ConfigureAwait(false);
        var entries = await EntriesAsync(cancellationToken).ConfigureAwait(false);
        var series = entry.TvdbId > 0
            ? await _matcher.ByIdAsync(sonarr, entry.TvdbId, library, cancellationToken).ConfigureAwait(false)
            : await _matcher.FindSeriesAsync(sonarr, media, library, entries, cancellationToken).ConfigureAwait(false);
        if (series is null || entry.Not?.Contains(series.TvdbId) == true)
        {
            return new QueueResult(QueueState.Waiting);
        }

        if (SeriesMatcher.IsSpecial(media, series, entries))
        {
            return new QueueResult(QueueState.Special, "TheTVDB lists this title under the specials of its series, which the plugin does not request.");
        }

        var known = library.ContainsKey(series.TvdbId);
        var (number, guessed) = await _matcher.SeasonOfAsync(sonarr, media, series, entries, cancellationToken).ConfigureAwait(false);
        var regular = series.Seasons.Where(s => s.Number > 0).ToList();
        var unsure = new QueueResult(QueueState.Unsure, "TheTVDB lists the series, but it is not certain which season this title is. Please pick it yourself.");
        if (number == 0)
        {
            return known && series.TakesNewSeasons && Takes(media, series, entries) ? new QueueResult(QueueState.Done) // Sonarr takes it by itself
                : SeriesMatcher.OwnSeason(media, series, entries) > 0 || media.Prequels().Count > 0 || regular.Count == 0 ? new QueueResult(QueueState.Waiting) // its season is still to come
                : unsure;
        }

        if (known && series.Monitored && series.Season(number) is { Whole: true })
        {
            return new QueueResult(QueueState.Done);
        }

        // Only counted on from the part before: nobody looks at it before it is requested, so Sonarr's episodes must say so too
        if (guessed && !(known && GuessProven(media, number, await _sonarr.EpisodesAsync(sonarr, series.Id, cancellationToken).ConfigureAwait(false))))
        {
            return unsure;
        }

        var outcome = await RequestAsync(settings, media, new DirectInput(media.Id, series.TvdbId, [number], false), [number]).ConfigureAwait(false);
        return outcome.Ok ? new QueueResult(QueueState.Done) : new QueueResult(QueueState.Failed, outcome.Message);
    }

    /// <summary>The guessed season begins within a month of the anime's start, of which AniList may know only the month.</summary>
    private static bool GuessProven(Media media, int season, IReadOnlyList<SonarrEpisode> episodes)
    {
        var first = episodes.Where(e => e.SeasonNumber == season && !string.IsNullOrEmpty(e.AirDate)).Select(e => e.AirDate!).Order(StringComparer.Ordinal).FirstOrDefault();
        return FinishRules.IsSeries(media)
            && media.StartDate is { Year: > 0, Month: > 0 } start
            && TitleMatch.DaysApart(start with { Day = start.Day is > 0 ? start.Day : 15 }, first) <= 31;
    }

    /// <summary>The anime, also when its season has left the page.</summary>
    private async Task<Media> AnywhereAsync(int aniListId, CancellationToken cancellationToken)
    {
        try
        {
            return await FindMediaAsync(aniListId, cancellationToken).ConfigureAwait(false);
        }
        catch (ServiceException)
        {
            return (await _aniList.MediaAsync([aniListId], cancellationToken).ConfigureAwait(false)).FirstOrDefault()
                ?? throw new ServiceException("AniList does not know this title any more.");
        }
    }

    private static SeriesInfo Info(SonarrSeries series, bool known)
        => new(series.TvdbId, series.Title, series.Year, series.Overview, known, known && series.Url.Length > 0 ? series.Url : null);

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

        return _picks.Apply(_matches.Apply(entries));
    }

    private async Task<SpecialEpisodes?> SpecialEpisodesAsync(SonarrConnection sonarr, Media media, SonarrSeries series, IReadOnlyDictionary<int, MapEntry> entries, CancellationToken cancellationToken)
    {
        try
        {
            return Specials.Find(media, entries[media.Id].TvdbOffset, series, await _sonarr.EpisodesAsync(sonarr, series.Id, cancellationToken).ConfigureAwait(false));
        }
        catch (ServiceException)
        {
            return null; // the dialog still says what it is
        }
    }

    private async Task<Media> FindMediaAsync(int aniListId, CancellationToken cancellationToken)
    {
        ServiceException? failure = null;
        foreach (var (_, season) in Season.OfPage(_time.GetUtcNow().LocalDateTime))
        {
            try
            {
                var hit = (await _aniList.SeasonAsync(season, cancellationToken).ConfigureAwait(false)).FirstOrDefault(m => m.Id == aniListId);
                if (hit is not null && hit.Format != "MOVIE")
                {
                    return hit;
                }
            }
            catch (ServiceException ex)
            {
                failure = ex; // the page shows the other seasons without this one too
            }
        }

        throw failure ?? new ServiceException("This title is no longer on the page. Please reload it.");
    }

    private async Task<RequestOutcome> RequestAsync(DirectSettings settings, DirectInput input, List<int> seasons)
    {
        var none = CancellationToken.None;
        var sonarr = settings.Sonarr;
        return await RequestAsync(settings, await FindMediaAsync(input.AniListId, none).ConfigureAwait(false), input, seasons).ConfigureAwait(false);
    }

    private async Task<RequestOutcome> RequestAsync(DirectSettings settings, Media media, DirectInput input, List<int> seasons)
    {
        var none = CancellationToken.None;
        var sonarr = settings.Sonarr;
        var library = await _sonarr.SeriesAsync(sonarr.BaseUrl, sonarr.ApiKey, none).ConfigureAwait(false);
        if (await _matcher.ByIdAsync(sonarr, input.TvdbId, library, none).ConfigureAwait(false) is not { } series)
        {
            return new RequestOutcome(false, "TheTVDB does not list this series any more.");
        }

        var entries = await EntriesAsync(none).ConfigureAwait(false);
        if (SeriesMatcher.IsSpecial(media, series, entries))
        {
            if (!input.Link || seasons[0] != 0)
            {
                return new RequestOutcome(false, "This is a special, which Sonarr keeps outside the regular seasons. Please switch it on in Sonarr by hand.");
            }

            _picks.Remove(media.Id);
            return new RequestOutcome(true, "Match saved.");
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

        var known = library.ContainsKey(series.TvdbId);
        var off = seasons.Select(n => series.Season(n)!).Where(s => !known || !s.Whole).ToList();
        if (input.NewSeasons ? !known || series.TakesNewSeasons || !Takes(media, series, entries) : off.Count == 0)
        {
            return new RequestOutcome(false, "This is already monitored in Sonarr. Nothing was changed.");
        }

        var message = "Added to Sonarr.";
        if (known)
        {
            await SwitchOnAsync(sonarr, series, seasons).ConfigureAwait(false);
            message = input.NewSeasons ? "New seasons are now monitored in Sonarr." : "Season switched on in Sonarr.";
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
        _matches.Forget(media.Id); // Sonarr now knows more than before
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
            var (season, guessed) = await _matcher.SeasonOfAsync(sonarr, media, series, entries, CancellationToken.None).ConfigureAwait(false);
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
