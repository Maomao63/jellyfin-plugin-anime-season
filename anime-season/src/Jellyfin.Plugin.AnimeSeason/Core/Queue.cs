using System.Text.Json;

namespace Jellyfin.Plugin.AnimeSeason.Core;

public static class QueueState
{
    public const string Waiting = "waiting"; // not listed yet
    public const string Unsure = "unsure"; // listed, but which season it is is not certain
    public const string Special = "special"; // listed under the specials, which are not requested
    public const string Failed = "failed"; // Sonarr refused or did not answer; tried again
    public const string Done = "done"; // in Sonarr, leaves the queue
}

/// <summary>What a look at TheTVDB brought for a queued anime.</summary>
public record QueueResult(string State, string Note = "");

/// <summary>An anime somebody wants although TheTVDB does not list it yet. TvdbId: the series, if picked by hand.</summary>
public record QueueEntry(int AniListId, int TvdbId, string Title, string Cover, string Start, Guid UserId, string By, DateTimeOffset Added, DateTimeOffset? Checked, string State, string Note)
{
    /// <summary>Gets the series the user has turned down for it.</summary>
    public IReadOnlyList<int>? Not { get; init; }
}

public record QueueDone(int AniListId, string Title, DateTimeOffset Done);

public record QueueContent(IReadOnlyList<QueueEntry> Entries, IReadOnlyList<QueueDone> Done);

/// <summary>Keeps the queue in a file. One that cannot be read is an error and never overwritten.</summary>
public class QueueStore
{
    private readonly string _path;
    private readonly Lock _lock = new();
    private volatile QueueContent _content = new([], []);
    private bool _unreadable;

    public QueueStore(string folder)
    {
        _path = Path.Combine(folder, "queue.json");
        try
        {
            if (File.Exists(_path))
            {
                _content = JsonSerializer.Deserialize<QueueContent>(File.ReadAllText(_path)) is { Entries: not null, Done: not null } content ? content : throw new JsonException();
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _unreadable = true;
        }
    }

    public QueueContent Current => _content;

    public void Change(Func<QueueContent, QueueContent> change)
    {
        lock (_lock)
        {
            if (_unreadable)
            {
                throw new ServiceException("The queue cannot be read. Please look at queue.json in the plugin's data folder.");
            }

            var next = change(_content);
            try
            {
                PrivateFile.Write(_path, next);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new ServiceException("The queue could not be saved. Please try again.", null, ex);
            }

            _content = next;
        }
    }
}

/// <summary>
/// The queue: looks whether TheTVDB lists the waiting anime by now and requests those in Sonarr
/// that are certain. What is not certain stays, with a note, for the user.
/// </summary>
public class SonarrQueue
{
    private const int Limit = 200;
    private const int KeptDone = 10;

    private static readonly TimeSpan s_keptFor = TimeSpan.FromDays(14);

    private readonly QueueStore _store;
    private readonly SonarrRequests _requests;
    private readonly TimeProvider _time;
    private readonly Func<Guid, bool> _allowed;
    private readonly SemaphoreSlim _running = new(1, 1);

    /// <param name="store">The queue.</param>
    /// <param name="requests">Looks for the anime and requests them.</param>
    /// <param name="time">The clock.</param>
    /// <param name="allowed">Whether a user may (still) request in Sonarr.</param>
    public SonarrQueue(QueueStore store, SonarrRequests requests, TimeProvider time, Func<Guid, bool>? allowed = null)
    {
        _allowed = allowed ?? (_ => true);
        _store = store;
        _requests = requests;
        _time = time;
    }

    public QueueContent Current => _store.Current;

    /// <summary>Queues an anime of the page and looks for it right away: it may be listed by now.</summary>
    public async Task<RequestOutcome> AddAsync(int aniListId, int tvdbId, Guid userId, string by, IReadOnlyList<int>? not = null)
    {
        var media = await _requests.OnPageAsync(aniListId, CancellationToken.None).ConfigureAwait(false);
        var full = false;
        _store.Change(q =>
        {
            var old = q.Entries.FirstOrDefault(e => e.AniListId == aniListId);
            full = old is null && q.Entries.Count >= Limit;
            return full ? q : q with
            {
                Entries = q.Entries.Where(e => e.AniListId != aniListId).Append(new QueueEntry(
                    aniListId,
                    Math.Max(0, tvdbId),
                    media.Title?.English ?? media.Title?.Romaji ?? media.Title?.Native ?? string.Empty,
                    media.CoverImage?.Large ?? media.CoverImage?.ExtraLarge ?? string.Empty,
                    media.StartDate is { Year: > 0 and var y, Month: > 0 and var m } d ? $"{y:D4}-{m:D2}" + (d.Day is > 0 and var day ? $"-{day:D2}" : string.Empty) : string.Empty,
                    old?.UserId ?? userId,
                    old?.By ?? by,
                    old?.Added ?? _time.GetUtcNow(),
                    null,
                    QueueState.Waiting,
                    string.Empty) { Not = not?.Take(50).ToList() }).ToList(),
            };
        });
        if (full)
        {
            return new RequestOutcome(false, "The queue is full.");
        }

        await CheckAsync(aniListId, CancellationToken.None).ConfigureAwait(false);
        return new RequestOutcome(true, Has(aniListId) ? "In the queue." : "TheTVDB lists it by now. It is in Sonarr.");
    }

    /// <summary>Takes an anime out, for the user who queued it or an administrator.</summary>
    public RequestOutcome Remove(int aniListId, Guid userId, bool isAdmin)
    {
        if (Current.Entries.FirstOrDefault(e => e.AniListId == aniListId) is { } entry && !isAdmin && entry.UserId != userId)
        {
            return new RequestOutcome(false, "Somebody else queued this title.");
        }

        _store.Change(q => q with { Entries = q.Entries.Where(e => e.AniListId != aniListId).ToList() });
        return new RequestOutcome(true, "Taken out of the queue.");
    }

    /// <summary>
    /// Takes an anime out that the user has just settled by hand: by saying which season it is, or by
    /// picking one of an unsure title. One that waits stays, as the user may want an earlier season as well.
    /// </summary>
    public void Settle(DirectInput input)
    {
        if (Current.Entries.Any(e => e.AniListId == input.AniListId && (input.Link || e.State is QueueState.Unsure or QueueState.Special)))
        {
            _store.Change(q => q with { Entries = q.Entries.Where(e => e.AniListId != input.AniListId).ToList() });
        }
    }

    /// <summary>
    /// Looks at every waiting anime, one after the other, or with an id only at that one. Returns what
    /// is in Sonarr now, or null without a look while another check is going on.
    /// </summary>
    public async Task<IReadOnlyList<string>?> CheckAsync(int aniListId, CancellationToken cancellationToken)
    {
        var requested = new List<string>();
        if (!await _running.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        try
        {
            foreach (var id in Current.Entries.Select(e => e.AniListId).Where(id => aniListId == 0 || id == aniListId).ToList())
            {
                cancellationToken.ThrowIfCancellationRequested();
                // It may have been taken out or changed while the others were checked
                if (Current.Entries.FirstOrDefault(e => e.AniListId == id) is not { } entry)
                {
                    continue;
                }

                var result = _allowed(entry.UserId)
                    ? await _requests.CheckQueuedAsync(entry, cancellationToken).ConfigureAwait(false)
                    : new QueueResult(QueueState.Failed, "This user may no longer request series in Sonarr.");
                var now = _time.GetUtcNow();
                if (result.State == QueueState.Done)
                {
                    requested.Add(entry.Title);
                }

                _store.Change(q => new QueueContent(
                    result.State == QueueState.Done
                        ? q.Entries.Where(e => e.AniListId != entry.AniListId).ToList()
                        : q.Entries.Select(e => e.AniListId != entry.AniListId ? e : e with { State = result.State, Note = result.Note, Checked = result.State == QueueState.Failed ? e.Checked : now }).ToList(),
                    (result.State == QueueState.Done ? q.Done.Prepend(new QueueDone(entry.AniListId, entry.Title, now)) : q.Done)
                        .Where(d => now - d.Done < s_keptFor).Take(KeptDone).ToList()));
            }
        }
        finally
        {
            _running.Release();
        }

        return requested;
    }

    private bool Has(int aniListId) => Current.Entries.Any(e => e.AniListId == aniListId);
}
