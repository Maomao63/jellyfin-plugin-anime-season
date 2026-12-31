namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>Addresses and keys of the Sonarr and Radarr that hold the anime; empty when not set up.</summary>
public record ArrSettings(string SonarrUrl, string SonarrKey, string RadarrUrl, string RadarrKey)
{
    public override string ToString() => "ArrSettings"; // keep the keys out of logs
}

/// <summary>What Sonarr and Radarr hold. A service that did not answer is empty and has a warning.</summary>
public record ArrSnapshot(IReadOnlyDictionary<int, SonarrSeries> Series, IReadOnlyList<RadarrMovie> Films, IReadOnlyList<string> Warnings)
{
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

    /// <summary>Makes the next <see cref="LoadAsync"/> ask again.</summary>
    public void Forget()
    {
        Interlocked.Increment(ref _forgotten);
        _cached = null;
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
}
