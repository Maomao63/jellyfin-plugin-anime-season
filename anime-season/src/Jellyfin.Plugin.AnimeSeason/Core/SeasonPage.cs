using System.Collections.Concurrent;

namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>
/// Everything the tab shows. Seerr is "ok" or "off" (not set up); it is only asked
/// when somebody requests something. SeriesVia says where this user requests series: "sonarr",
/// "seerr" or "" for nowhere. Resolving: some titles are still being matched, so ask again soon.
/// Nothing can be requested while it is unclear what the user already has. Updating: newer lists of
/// Sonarr and Radarr are on their way, so ask again in a moment.
/// </summary>
public record SeasonPageView(IReadOnlyList<SeasonView> Seasons, string Seerr, string SeriesVia, bool CanRequestFilms, IReadOnlyList<string> Warnings, bool Resolving = false, bool Updating = false)
{
    /// <summary>For users who do not manage the server: no addresses of Sonarr and Radarr.</summary>
    public SeasonPageView WithoutArrLinks()
        => this with { Seasons = Seasons.Select(s => s with { Items = s.Items.Select(i => i with { ArrLink = null }).ToList() }).ToList() };
}

/// <summary>Collects the data of the tab. Only AniList is essential, all else may fail.</summary>
public class SeasonPage
{
    private static readonly IReadOnlyDictionary<int, MapEntry> s_noEntries = new Dictionary<int, MapEntry>();

    private static readonly TimeSpan s_libraryTime = TimeSpan.FromSeconds(30);

    private readonly AniListClient _aniList;
    private readonly MappingStore _mapping;
    private readonly ArrStatus _arr;
    private readonly ILibraryIndex _library;
    private readonly Func<bool> _seerrReady;
    private readonly PickStore? _picks;
    private readonly AutoMatches? _matches;
    private readonly QueueStore? _queue;
    private readonly TimeSpan _patience;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<Guid, CachedLibrary> _libraries = new(); // by user

    public SeasonPage(AniListClient aniList, MappingStore mapping, ArrStatus arr, ILibraryIndex library, Func<bool> seerrReady, TimeProvider time, PickStore? picks = null, AutoMatches? matches = null, TimeSpan? patience = null, QueueStore? queue = null)
    {
        _aniList = aniList;
        _mapping = mapping;
        _arr = arr;
        _library = library;
        _seerrReady = seerrReady;
        _time = time;
        _picks = picks;
        _matches = matches;
        _queue = queue;
        _patience = patience ?? TimeSpan.FromSeconds(3);
    }

    /// <param name="userId">The user the page is for.</param>
    /// <param name="direct">Whether this user requests series in Sonarr.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public async Task<SeasonPageView> LoadAsync(Guid userId, bool direct, CancellationToken cancellationToken)
    {
        var warnings = new List<string>();
        var arrStatus = _arr.LoadAsync(cancellationToken);
        var mapping = _mapping.EntriesAsync(cancellationToken);
        var lists = await ListsAsync(warnings, cancellationToken).ConfigureAwait(false);

        var complete = true;
        var entries = s_noEntries;
        try
        {
            entries = await mapping.ConfigureAwait(false);
        }
        catch (ServiceException ex)
        {
            complete = false;
            warnings.Add(ex.Message + " Titles you have are not recognised, so requests are blocked.");
        }

        var media = lists.SelectMany(l => l.Media).ToList();
        var arr = await arrStatus.ConfigureAwait(false);
        warnings.AddRange(arr.Warnings);
        var checking = new HashSet<int>();
        if (complete && arr.Series.Count > 0 && _matches is not null)
        {
            var listed = _picks?.Apply(entries) ?? entries;
            if (_matches.Pending(media, listed, arr.Series) is { Count: > 0 } pending)
            {
                await Task.WhenAny(_matches.Start(pending, listed, arr.Series), Task.Delay(_patience, _time, cancellationToken)).ConfigureAwait(false);
                checking = _matches.Pending(media, listed, arr.Series).Select(m => m.Id).ToHashSet();
            }

            entries = _matches.Apply(entries);
        }

        entries = _picks?.Apply(entries) ?? entries;
        entries = Catalog.WithTitles(media, entries, arr);
        arr = await _arr.WithSpecialsAsync(arr, media, entries, cancellationToken).ConfigureAwait(false);
        var library = new LibrarySnapshot([], []);
        try
        {
            var ids = Catalog.LookupIds(media, entries);
            library = Library(userId, ids.Tvdb, ids.TmdbTv, ids.TmdbMovies);
        }
#pragma warning disable CA1031 // whatever breaks in Jellyfin's library must not hide the page
        catch (Exception)
#pragma warning restore CA1031
        {
            complete = false;
            warnings.Add("The Jellyfin library could not be read. Titles you have are not recognised, so requests are blocked.");
        }

        var shown = Catalog.InLibrary(media, entries, library);
        IReadOnlyDictionary<int, Media> known;
        try
        {
            known = await _aniList.WithPrequelsAsync(shown, cancellationToken).ConfigureAwait(false);
        }
        catch (ServiceException)
        {
            known = shown.DistinctBy(m => m.Id).ToDictionary(m => m.Id);
            warnings.Add("AniList answered only in part. Sequels you have may not be marked.");
        }

        var ready = _seerrReady();
        return new SeasonPageView(
            lists.Select(l => Catalog.Build(l.Season, l.Media, entries, known, library, arr, direct, checking) with { When = l.When }).Select(v => direct ? Queued(v) : v).ToList(),
            ready ? "ok" : "off",
            !complete ? string.Empty : direct ? "sonarr" : ready ? "seerr" : string.Empty,
            complete && ready,
            warnings,
            checking.Count > 0,
            arr.Updating);
    }

    /// <summary>Marks the titles in the queue nothing better is known about.</summary>
    private SeasonView Queued(SeasonView view)
    {
        var waiting = _queue?.Current.Entries.ToDictionary(e => e.AniListId, e => e.State) ?? [];
        return waiting.Count == 0 ? view : view with
        {
            Items = view.Items.Select(i => i.State is CardState.Missing or CardState.Unmapped && waiting.TryGetValue(i.AniListId, out var state) ? i with { Queue = state } : i).ToList(),
        };
    }

    /// <summary>Reading all episodes is a lot of work for Jellyfin, and the open tab asks every 15 seconds.</summary>
    private LibrarySnapshot Library(Guid userId, HashSet<int> tvdb, HashSet<int> tmdbTv, HashSet<int> tmdbMovies)
    {
        var now = _time.GetUtcNow();
        if (_libraries.TryGetValue(userId, out var cached) && now - cached.Read < s_libraryTime
            && cached.Tvdb.SetEquals(tvdb) && cached.TmdbTv.SetEquals(tmdbTv) && cached.TmdbMovies.SetEquals(tmdbMovies))
        {
            return cached.Snapshot;
        }

        var snapshot = _library.Load(userId, tvdb, tmdbTv, tmdbMovies);
        _libraries[userId] = new CachedLibrary(snapshot, tvdb, tmdbTv, tmdbMovies, now);
        return snapshot;
    }

    private async Task<List<(string When, Season Season, IReadOnlyList<Media> Media)>> ListsAsync(List<string> warnings, CancellationToken cancellationToken)
    {
        var lists = new List<(string, Season, IReadOnlyList<Media>)>();
        ServiceException? failure = null;
        foreach (var (when, season) in Season.OfPage(_time.GetUtcNow().LocalDateTime))
        {
            try
            {
                lists.Add((when, season, await _aniList.SeasonAsync(season, cancellationToken).ConfigureAwait(false)));
            }
            catch (ServiceException ex)
            {
                failure = ex;
                warnings.Add($"{season.Label}: {ex.Message}");
            }
        }

        return lists.Count > 0 ? lists : throw failure!;
    }

    private sealed record CachedLibrary(LibrarySnapshot Snapshot, HashSet<int> Tvdb, HashSet<int> TmdbTv, HashSet<int> TmdbMovies, DateTimeOffset Read);
}
