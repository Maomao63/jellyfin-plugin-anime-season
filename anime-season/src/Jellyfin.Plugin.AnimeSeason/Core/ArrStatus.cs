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

/// <summary>Reads Sonarr and Radarr for the tab, at most every ten seconds: the open tab asks every 15.</summary>
public class ArrStatus
{
    private static readonly TimeSpan s_cacheTime = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_afterError = TimeSpan.FromSeconds(60); // else every open tab would wait for a service that hangs
    private static readonly TimeSpan s_episodeTime = TimeSpan.FromSeconds(60); // a switch of an episode that has not aired shows in no list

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
            if (_cached is { } cached && cached.Settings == s && _time.GetUtcNow() - cached.Fetched < (cached.Failed ? s_afterError : s_cacheTime))
            {
                return cached.Snapshot;
            }

            var before = _forgotten;
            var warnings = new List<string>();
            var failed = false;
            void Fail() => failed = true;
            var series = ReadAsync("Sonarr", "series", s.SonarrUrl, s.SonarrKey, _sonarr.SeriesAsync, ArrSnapshot.Empty.Series, warnings, Fail, cancellationToken);
            var films = ReadAsync("Radarr", "films", s.RadarrUrl, s.RadarrKey, _radarr.MoviesAsync, ArrSnapshot.Empty.Films, warnings, Fail, cancellationToken);
            var snapshot = new ArrSnapshot(await series.ConfigureAwait(false), await films.ConfigureAwait(false), warnings);
            _cached = before == _forgotten ? new Cached(s, snapshot, _time.GetUtcNow(), failed) : null;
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
        Interlocked.Increment(ref _forgotten);
        _cached = null;
        _episodes.Clear();
    }

    private async Task<IReadOnlyList<SonarrEpisode>> EpisodesAsync(SonarrSeries series, CancellationToken cancellationToken)
    {
        var s = _settings();
        if (_episodes.TryGetValue(series.Id, out var cached) && cached.Settings == s && cached.Mark == series.Mark && _time.GetUtcNow() - cached.Fetched < s_episodeTime)
        {
            return cached.Episodes;
        }

        var before = _forgotten;
        try
        {
            var episodes = await _sonarr.EpisodesAsync(new SonarrConnection(s.SonarrUrl, s.SonarrKey), series.Id, cancellationToken).ConfigureAwait(false);
            if (before == _forgotten)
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
            }
        }

        lock (warnings)
        {
            warnings.Add($"{problem} Requested {titles} are therefore not marked.");
        }

        return fallback;
    }

    private sealed record Cached(ArrSettings Settings, ArrSnapshot Snapshot, DateTimeOffset Fetched, bool Failed);

    private sealed record CachedEpisodes(ArrSettings Settings, string Mark, IReadOnlyList<SonarrEpisode> Episodes, DateTimeOffset Fetched);
}
