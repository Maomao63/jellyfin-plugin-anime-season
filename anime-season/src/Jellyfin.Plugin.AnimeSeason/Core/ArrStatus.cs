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

    public static ArrSnapshot Empty { get; } = new(new Dictionary<int, SonarrSeries>(), [], []);
}

/// <summary>Reads Sonarr and Radarr for the tab, at most once a minute.</summary>
public class ArrStatus
{
    private static readonly TimeSpan s_cacheTime = TimeSpan.FromSeconds(60);

    private readonly SonarrClient _sonarr;
    private readonly RadarrClient _radarr;
    private readonly Func<ArrSettings> _settings;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<int, CachedEpisodes> _episodes = new(); // by Sonarr's series id
    private volatile Cached? _cached;
    private volatile int _forgotten; // counts calls of Forget, so a read that began before is not kept

    public ArrStatus(SonarrClient sonarr, RadarrClient radarr, Func<ArrSettings> settings, TimeProvider time)
    {
        _sonarr = sonarr;
        _radarr = radarr;
        _settings = settings;
        _time = time;
    }

    public async Task<ArrSnapshot> LoadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var s = _settings();
            if (_cached is { } cached && cached.Settings == s && _time.GetUtcNow() - cached.Fetched < s_cacheTime)
            {
                return cached.Snapshot;
            }

            var before = _forgotten;
            var warnings = new List<string>();
            var series = ReadAsync("Sonarr", "series", s.SonarrUrl, s.SonarrKey, _sonarr.SeriesAsync, ArrSnapshot.Empty.Series, warnings, cancellationToken);
            var films = ReadAsync("Radarr", "films", s.RadarrUrl, s.RadarrKey, _radarr.MoviesAsync, ArrSnapshot.Empty.Films, warnings, cancellationToken);
            var snapshot = new ArrSnapshot(await series.ConfigureAwait(false), await films.ConfigureAwait(false), warnings);
            _cached = warnings.Count == 0 && before == _forgotten ? new Cached(s, snapshot, _time.GetUtcNow()) : null;
            return snapshot;
        }
        finally
        {
            _gate.Release();
        }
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
        var ids = wanted.Select(x => x.Series!.Id).Distinct().ToList();
        var lists = await Task.WhenAll(ids.Select(id => EpisodesAsync(id, cancellationToken))).ConfigureAwait(false);
        var episodes = ids.Zip(lists).ToDictionary(x => x.First, x => x.Second);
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
        Interlocked.Increment(ref _forgotten);
        _cached = null;
        _episodes.Clear();
    }

    private async Task<IReadOnlyList<SonarrEpisode>> EpisodesAsync(int seriesId, CancellationToken cancellationToken)
    {
        var s = _settings();
        if (_episodes.TryGetValue(seriesId, out var cached) && cached.Settings == s && _time.GetUtcNow() - cached.Fetched < s_cacheTime)
        {
            return cached.Episodes;
        }

        var before = _forgotten;
        try
        {
            var episodes = await _sonarr.EpisodesAsync(new SonarrConnection(s.SonarrUrl, s.SonarrKey), seriesId, cancellationToken).ConfigureAwait(false);
            if (before == _forgotten)
            {
                _episodes[seriesId] = new CachedEpisodes(s, episodes, _time.GetUtcNow());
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
        List<string> warnings,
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
            }
        }

        lock (warnings)
        {
            warnings.Add($"{problem} Requested {titles} are therefore not marked.");
        }

        return fallback;
    }

    private sealed record Cached(ArrSettings Settings, ArrSnapshot Snapshot, DateTimeOffset Fetched);

    private sealed record CachedEpisodes(ArrSettings Settings, IReadOnlyList<SonarrEpisode> Episodes, DateTimeOffset Fetched);
}
