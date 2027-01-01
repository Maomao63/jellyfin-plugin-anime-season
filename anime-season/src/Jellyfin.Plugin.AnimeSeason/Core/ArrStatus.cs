using System.Collections.Concurrent;

namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>Addresses and keys of the Sonarr and Radarr that hold the anime; empty when not set up.</summary>
public record ArrSettings(string SonarrUrl, string SonarrKey, string RadarrUrl, string RadarrKey)
{
    public override string ToString() => "ArrSettings"; // keep the keys out of logs
}

/// <summary>What Sonarr and Radarr hold. A service that did not answer is empty and has a warning.</summary>
public record ArrSnapshot(IReadOnlyDictionary<int, SonarrSeries> Series, IReadOnlyList<RadarrMovie> Films, IReadOnlyList<string> Warnings)
{
    /// <summary>Gets what Sonarr holds of the anime that are specials, by AniList id.</summary>
    public IReadOnlyDictionary<int, SpecialEpisodes> Specials { get; init; } = new Dictionary<int, SpecialEpisodes>();

    /// <summary>Gets a value indicating whether a newer snapshot is on its way.</summary>
    public bool Updating { get; init; }

    public static ArrSnapshot Empty { get; } = new(new Dictionary<int, SonarrSeries>(), [], []);
}

/// <summary>
/// Reads Sonarr and Radarr for the tab, at most every ten seconds: the open tab asks every 15. A
/// large library takes Sonarr a second or more, so the tab gets the last snapshot at once while a
/// new one is read in the background.
/// </summary>
public class ArrStatus
{
    private static readonly TimeSpan s_cacheTime = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_afterError = TimeSpan.FromSeconds(60); // else every open tab would wait for a service that hangs
    private static readonly TimeSpan s_episodeTime = TimeSpan.FromSeconds(60); // a switch of an episode that has not aired shows in no list

    private readonly SonarrClient _sonarr;
    private readonly RadarrClient _radarr;
    private readonly Func<ArrSettings> _settings;
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private readonly ConcurrentDictionary<int, CachedEpisodes> _episodes = new(); // by Sonarr's series id
    private volatile Cached? _cached;
    private Cached? _last; // the last snapshot, also after Forget
    private Reading? _reading;
    private int _forgotten; // counts calls of Forget, so a read that began before is not kept

    public ArrStatus(SonarrClient sonarr, RadarrClient radarr, Func<ArrSettings> settings, TimeProvider time)
    {
        _sonarr = sonarr;
        _radarr = radarr;
        _settings = settings;
        _time = time;
    }

    public async Task<ArrSnapshot> LoadAsync(CancellationToken cancellationToken)
    {
        var s = _settings();
        Cached? cached;
        Reading reading;
        lock (_lock)
        {
            cached = _cached is { } c && c.Settings == s ? c : null;
            if (cached is not null && _time.GetUtcNow() - cached.Fetched < (cached.Failed ? s_afterError : s_cacheTime))
            {
                return cached.Snapshot;
            }

            if (_reading is null || _reading.Task.IsCompleted || _reading.Settings != s || _reading.Before != _forgotten)
            {
                var before = _forgotten;
                // Goes on when the page is closed, so the next one finds the result
                _reading = new Reading(s, before, Task.Run(() => ReadAllAsync(s, before), CancellationToken.None));
            }

            reading = _reading;
        }

        return cached is not null
            ? cached.Snapshot with { Updating = true }
            : await reading.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<ArrSnapshot> ReadAllAsync(ArrSettings s, int before)
    {
        var began = _time.GetUtcNow();
        var old = _last is { } last && last.Settings == s ? last.Snapshot : ArrSnapshot.Empty;
        var warnings = new List<string>();
        var failed = false;
        void Fail() => failed = true;
        var series = ReadAsync("Sonarr", "series", s.SonarrUrl, s.SonarrKey, _sonarr.SeriesAsync, old.Series, old.Series.Count > 0, warnings, Fail, CancellationToken.None);
        var films = ReadAsync("Radarr", "films", s.RadarrUrl, s.RadarrKey, _radarr.MoviesAsync, old.Films, old.Films.Count > 0, warnings, Fail, CancellationToken.None);
        var snapshot = new ArrSnapshot(await series.ConfigureAwait(false), await films.ConfigureAwait(false), warnings);
        lock (_lock)
        {
            if (before == _forgotten)
            {
                _cached = _last = new Cached(s, snapshot, began, failed);
            }
        }

        return snapshot;
    }

    /// <summary>
    /// Adds what Sonarr holds of the anime that are specials: only their single episodes tell, not
    /// season 0 as a whole. Those of a series that does not answer stay unknown.
    /// </summary>
    public async Task<ArrSnapshot> WithSpecialsAsync(ArrSnapshot snapshot, IEnumerable<Media> media, IReadOnlyDictionary<int, MapEntry> entries, CancellationToken cancellationToken)
    {
        var wanted = media
            .DistinctBy(m => m.Id)
            .Select(m => (Media: m, Entry: entries.GetValueOrDefault(m.Id)))
            .Where(x => x is { Media.Format: not "MOVIE", Entry.Special: true })
            .Select(x => (x.Media, Offset: x.Entry!.TvdbOffset, Series: snapshot.Series.GetValueOrDefault(x.Entry.TvdbId)))
            .Where(x => x.Series is { Id: > 0 })
            .ToList();
        var shows = wanted.Select(x => x.Series!).DistinctBy(s => s.Id).ToList();
        var lists = await Task.WhenAll(shows.Select(s => EpisodesAsync(s, cancellationToken))).ConfigureAwait(false);
        var episodes = shows.Zip(lists).ToDictionary(x => x.First.Id, x => x.Second);
        var found = new Dictionary<int, SpecialEpisodes>();
        foreach (var (anime, offset, series) in wanted)
        {
            if (Specials.Find(anime, offset, series!, episodes[series!.Id]) is { } special)
            {
                found[anime.Id] = special;
            }
        }

        return snapshot with { Specials = found };
    }

    /// <summary>Makes the next <see cref="LoadAsync"/> ask again.</summary>
    public void Forget()
    {
        lock (_lock)
        {
            _forgotten++;
            _cached = null;
        }

        _episodes.Clear();
    }

    private async Task<IReadOnlyList<SonarrEpisode>> EpisodesAsync(SonarrSeries series, CancellationToken cancellationToken)
    {
        var s = _settings();
        if (_episodes.TryGetValue(series.Id, out var cached) && cached.Settings == s && cached.Mark == series.Mark && _time.GetUtcNow() - cached.Fetched < s_episodeTime)
        {
            return cached.Episodes;
        }

        var before = Volatile.Read(ref _forgotten);
        try
        {
            var episodes = await _sonarr.EpisodesAsync(new SonarrConnection(s.SonarrUrl, s.SonarrKey), series.Id, cancellationToken).ConfigureAwait(false);
            if (before == Volatile.Read(ref _forgotten))
            {
                _episodes[series.Id] = new CachedEpisodes(s, series.Mark, episodes, _time.GetUtcNow());
            }

            return episodes;
        }
        catch (ServiceException)
        {
            return [];
        }
    }

    private static async Task<T> ReadAsync<T>(
        string service,
        string titles,
        string url,
        string key,
        Func<string, string, CancellationToken, Task<T>> read,
        T fallback,
        bool known, // the fallback is what the service said last
        List<string> warnings,
        Action fail,
        CancellationToken cancellationToken)
    {
        var problem = $"{service} is not set up in the plugin settings yet.";
        if (url.Length > 0 && key.Length > 0)
        {
            try
            {
                return await read(url, key, cancellationToken).ConfigureAwait(false);
            }
            catch (ServiceException ex)
            {
                problem = ex.Message;
                fail();
                if (known)
                {
                    return fallback; // a short break must not turn every card back to "Request"
                }
            }
        }

        lock (warnings)
        {
            warnings.Add($"{problem} Requested {titles} are therefore not marked.");
        }

        return fallback;
    }

    private sealed record Reading(ArrSettings Settings, int Before, Task<ArrSnapshot> Task);

    private sealed record Cached(ArrSettings Settings, ArrSnapshot Snapshot, DateTimeOffset Fetched, bool Failed);

    private sealed record CachedEpisodes(ArrSettings Settings, string Mark, IReadOnlyList<SonarrEpisode> Episodes, DateTimeOffset Fetched);
}
