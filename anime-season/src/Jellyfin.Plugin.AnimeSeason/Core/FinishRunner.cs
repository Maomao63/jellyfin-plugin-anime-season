namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>German: name new categories in German, as the server's language is German.</summary>
public record FinishSettings(string SonarrUrl, string SonarrKey, IReadOnlyList<Guid> Users, bool German = false)
{
    public override string ToString() => "FinishSettings"; // keep the key out of logs
}

/// <summary>
/// Checked: anime found in Sonarr or (films) in Jellyfin. Skipped: complete in Sonarr, but not yet in Jellyfin.
/// </summary>
public record FinishSummary(int Checked, int Added, int Removed, int Skipped, IReadOnlyList<string> Notes);

/// <summary>
/// Puts finished anime of the current and the previous season into the watchlist category
/// "Fall 2026-Finish" of the chosen users.
/// Everything is read and decided before the first change; any error until then changes nothing.
/// </summary>
public class FinishRunner
{
    private const string SourcePrefix = "anime-season:";

    private readonly AniListClient _aniList;
    private readonly MappingStore _mapping;
    private readonly SonarrClient _sonarr;
    private readonly ILibraryIndex _library;
    private readonly IWatchlistSync _watchlist;
    private readonly Func<FinishSettings?> _settings;
    private readonly FinishStateStore _states;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _running = new(1, 1);

    public FinishRunner(
        AniListClient aniList,
        MappingStore mapping,
        SonarrClient sonarr,
        ILibraryIndex library,
        IWatchlistSync watchlist,
        Func<FinishSettings?> settings,
        FinishStateStore states,
        TimeProvider time)
    {
        _aniList = aniList;
        _mapping = mapping;
        _sonarr = sonarr;
        _library = library;
        _watchlist = watchlist;
        _settings = settings;
        _states = states;
        _time = time;
    }

    public async Task<FinishSummary> RunAsync(CancellationToken cancellationToken)
    {
        if (!await _running.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            throw new ServiceException("A check is already running.");
        }

        try
        {
            return await CheckAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _running.Release();
        }
    }

    private static string CategoryName(Season season, bool german) => (german ? season.GermanLabel : season.Label) + "-Finish";

    private async Task<FinishSummary> CheckAsync(CancellationToken cancellationToken)
    {
        var settings = _settings() ?? throw new ServiceException("Season-Finish is switched off.");
        if (_watchlist.Problem is { } problem)
        {
            throw new ServiceException(problem);
        }

        if (settings.Users.Count == 0)
        {
            throw new ServiceException("No user is chosen for Season-Finish.");
        }

        var current = Season.Of(_time.GetUtcNow().LocalDateTime);
        var previous = current.Previous();
        var state = _states.Load();
        foreach (var known in state.Values)
        {
            // Older than last season: the category stays as it is and is no longer managed.
            foreach (var (id, _) in known.Where(e => e.Value.Season.IsBefore(previous)).ToList())
            {
                known.Remove(id);
            }
        }

        // Read
        var tracked = state.Values.SelectMany(s => s.Keys).ToHashSet();
        var candidates = await CandidatesAsync(previous, current, tracked, cancellationToken).ConfigureAwait(false);
        var all = await _aniList.WithPrequelsAsync(candidates.Values.Where(FinishRules.IsSeries).ToList(), cancellationToken).ConfigureAwait(false);
        var entries = await _mapping.EntriesAsync(cancellationToken).ConfigureAwait(false);
        var series = await _sonarr.SeriesAsync(settings.SonarrUrl, settings.SonarrKey, cancellationToken).ConfigureAwait(false);
        if (series.Count == 0)
        {
            throw new ServiceException("Sonarr reports no series (wrong address?).");
        }

        var verdicts = candidates.Values
            .Where(FinishRules.IsSeries)
            .ToDictionary(m => m.Id, m => FinishRules.Evaluate(m, all, entries, series));
        var ids = Catalog.LookupIds(candidates.Values, entries);

        // Decide
        var notes = new List<string>();
        var plans = new List<UserPlan>();
        var films = new HashSet<int>();
        var skipped = new HashSet<int>();
        foreach (var user in settings.Users)
        {
            var known = state.GetValueOrDefault(user) ?? new Dictionary<int, FinishEntry>();
            var library = _library.Load(user, ids.Tvdb, ids.TmdbTv, ids.TmdbMovies);
            if (library.Series.Count == 0 && library.Movies.Count == 0 && known.Values.Any(e => e.Listed))
            {
                // More likely a missing disk than every anime deleted at once.
                throw new ServiceException("Jellyfin finds none of the known anime (library offline?).");
            }

            var plan = new UserPlan(user, known);
            foreach (var media in candidates.Values.OrderBy(m => m.Id))
            {
                // Without a date a title stays where it is instead of moving on every quarter.
                Season? before = known.TryGetValue(media.Id, out var entry) ? entry.Season : null;
                Guid? item;
                Season season;
                if (FinishRules.IsSeries(media))
                {
                    item = FinishedSeries(media, verdicts[media.Id], entries, library, notes, skipped);
                    season = media.EndSeason() ?? before ?? current;
                }
                else
                {
                    item = library.FindMovie(Catalog.MovieIds(media, entries))?.Id;
                    season = media.StartSeason() ?? before ?? current;
                    if (item is not null)
                    {
                        films.Add(media.Id);
                    }
                }

                if (item is not null && !season.IsBefore(previous))
                {
                    plan.Wanted[media.Id] = (current.IsBefore(season) ? current : season, item.Value);
                }
            }

            KeepMissing(plan, candidates, library, notes);
            plans.Add(plan);
        }

        // Change
        int added = 0, removed = 0;
        try
        {
            foreach (var plan in plans)
            {
                state[plan.User] = plan.Known;
                var result = await ApplyAsync(plan, previous, current, candidates, verdicts, notes, settings.German).ConfigureAwait(false);
                added += result.Added;
                removed += result.Removed;
            }
        }
        finally
        {
            _states.Save(state);
        }

        var inSonarr = verdicts.Values.Count(v => v.Reason is not (FinishRules.NotMapped or FinishRules.NotInSonarr));
        return new FinishSummary(inSonarr + films.Count, added, removed, skipped.Count, notes.Distinct().ToList());
    }

    /// <summary>
    /// When Jellyfin shows no series at all, or no films, that library is more likely offline than
    /// emptied: what is listed of that kind stays.
    /// </summary>
    private static void KeepMissing(UserPlan plan, Dictionary<int, Media> candidates, LibrarySnapshot library, List<string> notes)
    {
        foreach (var (id, entry) in plan.Known.Where(k => k.Value.Listed && !plan.Wanted.ContainsKey(k.Key)))
        {
            if (candidates.TryGetValue(id, out var media)
                && (FinishRules.IsSeries(media) ? library.Series.Count : library.Movies.Count) == 0)
            {
                plan.Wanted[id] = (entry.Season, entry.ItemId);
                notes.Add(FinishRules.IsSeries(media)
                    ? "Jellyfin shows none of the series right now, so the entries stay."
                    : "Jellyfin shows none of the films right now, so the entries stay.");
            }
        }
    }

    /// <summary>
    /// Series of both seasons that are running or ended in one of them, their films, and every
    /// title handled before.
    /// </summary>
    private async Task<Dictionary<int, Media>> CandidatesAsync(Season previous, Season current, HashSet<int> tracked, CancellationToken cancellationToken)
    {
        var result = new Dictionary<int, Media>();
        foreach (var season in new[] { previous, current })
        {
            foreach (var media in await _aniList.SeasonAsync(season, cancellationToken).ConfigureAwait(false))
            {
                var isCandidate = media.Format == "MOVIE"
                    || (FinishRules.IsSeries(media)
                        && (media.Status == "RELEASING"
                            || (media.Status == "FINISHED" && (media.EndSeason() is not { } end || end == previous || end == current))));
                if (isCandidate || tracked.Contains(media.Id))
                {
                    result[media.Id] = media;
                }
            }
        }

        var missing = tracked.Where(id => !result.ContainsKey(id)).Order().ToList();
        if (missing.Count > 0)
        {
            foreach (var media in await _aniList.MediaAsync(missing, cancellationToken).ConfigureAwait(false))
            {
                result[media.Id] = media;
            }
        }

        return result;
    }

    /// <summary>The Jellyfin item to list when the anime is complete there too, else null.</summary>
    private static Guid? FinishedSeries(
        Media media,
        Verdict verdict,
        IReadOnlyDictionary<int, MapEntry> entries,
        LibrarySnapshot library,
        List<string> notes,
        HashSet<int> skipped)
    {
        if (!verdict.Complete)
        {
            return null;
        }

        var tmdb = Targets.Tmdb(media, entries) is { MediaType: Targets.Tv } target ? target.TmdbId : 0;
        var series = library.FindSeries(verdict.TvdbId, tmdb, verdict.Season);
        var season = series?.Season(verdict.Season);
        if (series is null || season is null || season.Have < verdict.Total)
        {
            skipped.Add(media.Id);
            notes.Add($"{media.DisplayTitle}: complete in Sonarr, Jellyfin shows {season?.Have ?? 0} of {verdict.Total} episodes");
            return null;
        }

        return series.Seasons.Count > 1 ? season.Id : series.Id;
    }

    private async Task<(int Added, int Removed)> ApplyAsync(
        UserPlan plan,
        Season previous,
        Season current,
        Dictionary<int, Media> candidates,
        Dictionary<int, Verdict> verdicts,
        List<string> notes,
        bool german)
    {
        // A title whose season or Jellyfin item changed is new to the watchlist. Take it out first
        // and ask whether the user had removed it, or its whole category, under its old identity.
        var moved = plan.Wanted
            .Where(w => plan.Known.TryGetValue(w.Key, out var e) && (e.Season != w.Value.Season || e.ItemId != w.Value.Item))
            .Select(w => w.Key)
            .ToHashSet();
        var results = new Dictionary<Season, SyncResult>();
        int added = 0, removed = 0;

        async Task SyncAsync(Season season, Func<int, bool> include)
        {
            var items = plan.Wanted
                .Where(w => w.Value.Season == season && include(w.Key))
                .Select(w => w.Value.Item)
                .Distinct()
                .ToList();
            var name = CategoryName(season, german);
            var result = await _watchlist.SyncAsync(plan.User, SourcePrefix + season.Key, name, items).ConfigureAwait(false);
            results[season] = result;
            added += result.Added;
            removed += result.Removed;
            switch (result.Status)
            {
                case "ok":
                    break;
                case "nameTaken":
                    notes.Add($"{name}: You already have a category with this name; it is left alone.");
                    break;
                case "deleted":
                    notes.Add($"{name}: The category was deleted and is not created again.");
                    break;
                default:
                    throw new ServiceException("The Watchlist plugin reports an error: " + result.Message);
            }
        }

        await SyncAsync(previous, id => !moved.Contains(id)).ConfigureAwait(false);
        await SyncAsync(current, id => !moved.Contains(id)).ConfigureAwait(false);

        var stayOut = moved
            .Where(id => plan.Known[id] is var e && (e.Dismissed || (results.TryGetValue(e.Season, out var r) && (r.Status == "deleted" || r.Dismissed.Contains(e.ItemId)))))
            .ToHashSet();
        foreach (var season in moved.Except(stayOut).Select(id => plan.Wanted[id].Season).Distinct().ToList())
        {
            await SyncAsync(season, id => !stayOut.Contains(id)).ConfigureAwait(false);
        }

        // Remember
        foreach (var id in stayOut)
        {
            plan.Known[id] = plan.Known[id] with { Dismissed = true, Listed = false };
        }

        foreach (var (id, (season, item)) in plan.Wanted.Where(w => !stayOut.Contains(w.Key)))
        {
            var dismissed = results[season].Dismissed.Contains(item);
            var listed = results[season].Status == "ok" && !dismissed;
            if (listed && !(plan.Known.TryGetValue(id, out var before) && before.Listed && before.Season == season))
            {
                notes.Add($"{candidates[id].DisplayTitle}: in {CategoryName(season, german)}");
            }

            plan.Known[id] = new FinishEntry(season.Name, season.Year, item, dismissed, listed);
        }

        foreach (var (id, entry) in plan.Known.Where(k => k.Value.Listed && !plan.Wanted.ContainsKey(k.Key)).ToList())
        {
            var media = candidates.GetValueOrDefault(id);
            var reason = verdicts.TryGetValue(id, out var v) && !v.Complete ? v.Reason : "no longer complete in Jellyfin";
            notes.Add($"{media?.DisplayTitle ?? $"AniList {id}"}: removed ({reason})");
            plan.Known[id] = entry with { Listed = false };
        }

        return (added, removed);
    }

    /// <summary>What one user should get: AniList id to season and Jellyfin item.</summary>
    private sealed record UserPlan(Guid User, Dictionary<int, FinishEntry> Known)
    {
        public Dictionary<int, (Season Season, Guid Item)> Wanted { get; } = new();
    }
}
