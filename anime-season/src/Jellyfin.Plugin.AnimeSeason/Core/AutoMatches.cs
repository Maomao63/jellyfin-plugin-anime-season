using System.Collections.Concurrent;
using System.Text.Json;

namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>
/// What the matcher found for an anime: TvdbId 0 for nothing certain, Season 0 when it stayed open.
/// Until says when to look again.
/// </summary>
public record AutoMatch(int TvdbId, int Season, DateTimeOffset Until);

/// <summary>
/// Matches the titles the mapping list does not lead to a season in Sonarr for, in the background,
/// and remembers the results. Without this a card would offer what Sonarr already has.
/// </summary>
public class AutoMatches
{
    private const int Parallel = 4;

    private static readonly TimeSpan s_certain = TimeSpan.FromDays(7);
    private static readonly TimeSpan s_open = TimeSpan.FromHours(12);
    private static readonly TimeSpan s_afterError = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan s_limit = TimeSpan.FromMinutes(5);

    private readonly AniListClient _aniList;
    private readonly SeriesMatcher _matcher;
    private readonly Func<SonarrConnection?> _sonarr;
    private readonly TimeProvider _time;
    private readonly string _path;
    private readonly ConcurrentDictionary<int, AutoMatch> _matches;
    private readonly Lock _lock = new();
    private Task? _running;

    public AutoMatches(string folder, AniListClient aniList, SeriesMatcher matcher, Func<SonarrConnection?> sonarr, TimeProvider time)
    {
        _path = Path.Combine(folder, "matches.json");
        _aniList = aniList;
        _matcher = matcher;
        _sonarr = sonarr;
        _time = time;
        _matches = Load();
    }

    /// <summary>The mapping list with the matches on top.</summary>
    public IReadOnlyDictionary<int, MapEntry> Apply(IReadOnlyDictionary<int, MapEntry> entries)
    {
        if (_matches.IsEmpty)
        {
            return entries;
        }

        var all = new Dictionary<int, MapEntry>(entries);
        foreach (var (id, match) in _matches.Where(m => m.Value.TvdbId > 0))
        {
            var old = entries.GetValueOrDefault(id) ?? new MapEntry(id, 0, [], 0, 0, 0);
            if (old.Special)
            {
                continue; // matched before the list knew it
            }

            var season = match.Season == 0 && old.TvdbId == match.TvdbId ? old.TvdbSeason : match.Season;
            all[id] = old with { TvdbId = match.TvdbId, TvdbSeason = season };
        }

        return all;
    }

    /// <summary>The anime whose place in Sonarr is still to be found out.</summary>
    public IReadOnlyList<Media> Pending(IEnumerable<Media> media, IReadOnlyDictionary<int, MapEntry> entries, IReadOnlyDictionary<int, SonarrSeries> series)
        => media.Where(m => !Known(m, entries, series) && !(_matches.TryGetValue(m.Id, out var match) && _time.GetUtcNow() < match.Until)).ToList();

    /// <summary>
    /// Looks the anime up in the background; one run at a time. The task ends with the run and
    /// never fails.
    /// </summary>
    public Task Start(IReadOnlyList<Media> pending, IReadOnlyDictionary<int, MapEntry> entries, IReadOnlyDictionary<int, SonarrSeries> series)
    {
        lock (_lock)
        {
            if (_running is { IsCompleted: false } running)
            {
                return running;
            }

            return _running = _sonarr() is { } sonarr && pending.Count > 0
                ? Task.Run(() => RunAsync(sonarr, pending, entries, series))
                : Task.CompletedTask;
        }
    }

    /// <summary>Forgets a match, so the title is looked up again.</summary>
    public void Forget(int aniListId) => _matches.TryRemove(aniListId, out _);

    /// <summary>Films and specials are not matched; a listed season that Sonarr has needs no search.</summary>
    private static bool Known(Media media, IReadOnlyDictionary<int, MapEntry> entries, IReadOnlyDictionary<int, SonarrSeries> series)
        => media.Format is "MOVIE" or "MUSIC"
            || (entries.GetValueOrDefault(media.Id) is { TvdbId: > 0 } own
                && (own.Special || series.GetValueOrDefault(own.TvdbId)?.Season(own.TvdbSeason) is not null));

    private async Task RunAsync(SonarrConnection sonarr, IReadOnlyList<Media> pending, IReadOnlyDictionary<int, MapEntry> entries, IReadOnlyDictionary<int, SonarrSeries> series)
    {
        using var limit = new CancellationTokenSource(s_limit);
        try
        {
            // All prequels in a few requests; one by one AniList would soon refuse
            await _aniList.WithPrequelsAsync(pending, limit.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ServiceException or OperationCanceledException)
        {
            // Titles that need no prequel can still be matched
        }

        try
        {
            await System.Threading.Tasks.Parallel.ForEachAsync(
                pending,
                new ParallelOptions { MaxDegreeOfParallelism = Parallel, CancellationToken = limit.Token },
                async (media, token) => _matches[media.Id] = await MatchAsync(sonarr, media, entries, series, token).ConfigureAwait(false)).ConfigureAwait(false);
            PrivateFile.Write(_path, new Dictionary<int, AutoMatch>(_matches));
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            // What was found so far stays in memory
        }
    }

    private async Task<AutoMatch> MatchAsync(SonarrConnection sonarr, Media media, IReadOnlyDictionary<int, MapEntry> entries, IReadOnlyDictionary<int, SonarrSeries> series, CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        try
        {
            if (await _matcher.FindSeriesAsync(sonarr, media, series, entries, cancellationToken).ConfigureAwait(false) is not { } show)
            {
                return new AutoMatch(0, 0, now + s_open);
            }

            var (season, guessed) = await _matcher.SeasonOfAsync(sonarr, media, show, entries, cancellationToken).ConfigureAwait(false);
            return new AutoMatch(show.TvdbId, season, now + (season > 0 && !guessed ? s_certain : s_open));
        }
        catch (ServiceException)
        {
            var old = _matches.GetValueOrDefault(media.Id);
            return new AutoMatch(old?.TvdbId ?? 0, old?.Season ?? 0, now + s_afterError);
        }
    }

    private ConcurrentDictionary<int, AutoMatch> Load()
    {
        try
        {
            return File.Exists(_path) ? new(JsonSerializer.Deserialize<Dictionary<int, AutoMatch>>(File.ReadAllText(_path)) ?? []) : new();
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return new(); // only a cache
        }
    }
}
