using System.Text.Json;

namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>
/// What the community list knows about one AniList id; 0 means unknown. Special: TVDB files it
/// under the specials (season 0) of a series, so that series' regular seasons are something else.
/// TvdbOffset: how many others come before it there. SpecialOf: that series, when the anime was
/// matched to another one since.
/// </summary>
public record MapEntry(int AniListId, int TmdbTv, int[] TmdbMovies, int TmdbSeason, int TvdbId, int TvdbSeason, bool Special = false, int TvdbOffset = 0, int SpecialOf = 0);

/// <summary>
/// The TMDB title an anime most likely is. MediaType is "movie" or "tv", Season 0 when unknown.
/// Guessed: the season was inferred from a prequel and should be confirmed.
/// </summary>
public record Target(string MediaType, int TmdbId, int Season, bool Guessed);

/// <summary>
/// Downloads Fribb/anime-lists (about 8 MB) once a day and keeps it in memory.
/// </summary>
public class MappingStore
{
    private const string Url = "https://raw.githubusercontent.com/Fribb/anime-lists/master/anime-list-full.json";

    private static readonly TimeSpan s_ttl = TimeSpan.FromHours(24);
    private static readonly TimeSpan s_retryWithOldList = TimeSpan.FromHours(1);
    private static readonly TimeSpan s_retryWithoutList = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(60);
    private static readonly JsonSerializerOptions s_json = new() { PropertyNameCaseInsensitive = true };

    private readonly HttpClient _http;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile IReadOnlyDictionary<int, MapEntry>? _entries;
    private Task _behind = Task.CompletedTask; // a refresh in the background
    private DateTimeOffset _nextAttempt = DateTimeOffset.MinValue;

    public MappingStore(HttpClient http, TimeProvider time)
    {
        _http = http;
        _time = time;
    }

    public Task<IReadOnlyDictionary<int, MapEntry>> EntriesAsync(CancellationToken cancellationToken)
    {
        // The list changes little from day to day, so nobody has to wait for the new one
        if (_entries is not { } last)
        {
            return RefreshAsync(cancellationToken);
        }

        if (_time.GetUtcNow() >= _nextAttempt && _behind.IsCompleted)
        {
            _behind = Task.Run(() => RefreshAsync(CancellationToken.None), CancellationToken.None);
        }

        return Task.FromResult(last);
    }

    private async Task<IReadOnlyDictionary<int, MapEntry>> RefreshAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_time.GetUtcNow() < _nextAttempt)
            {
                return _entries ?? throw new ServiceException("The anime mapping list cannot be reached right now.");
            }

            try
            {
                _entries = await DownloadAsync(cancellationToken).ConfigureAwait(false);
                _nextAttempt = _time.GetUtcNow() + s_ttl;
            }
            catch (ServiceException)
            {
                _nextAttempt = _time.GetUtcNow() + (_entries is null ? s_retryWithoutList : s_retryWithOldList);
                if (_entries is null)
                {
                    throw;
                }
            }

            return _entries;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static MapEntry? Read(JsonElement element)
    {
        try
        {
            var raw = element.Deserialize<RawEntry>(s_json);
            return raw is { Anilist_id: > 0 }
                ? new MapEntry(
                    raw.Anilist_id.Value,
                    raw.Themoviedb_id?.Tv ?? 0,
                    raw.Themoviedb_id?.Movie ?? [],
                    raw.Season?.Tmdb ?? 0,
                    raw.Tvdb_id ?? 0,
                    raw.Season?.Tvdb ?? 0,
                    raw.Season?.Tvdb == 0,
                    Math.Max(0, raw.Episode_offset?.Tvdb ?? 0))
                : null;
        }
        catch (JsonException)
        {
            return null; // one odd entry must not sink the whole list
        }
    }

    private async Task<IReadOnlyDictionary<int, MapEntry>> DownloadAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(s_timeout);
        try
        {
            using var response = await _http.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new ServiceException($"The anime mapping list answered with error {(int)response.StatusCode}.", (int)response.StatusCode);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(stream, default, timeout.Token).ConfigureAwait(false);
            var entries = new Dictionary<int, MapEntry>();
            if (document.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in document.RootElement.EnumerateArray())
                {
                    if (Read(element) is { } entry)
                    {
                        entries[entry.AniListId] = entry;
                    }
                }
            }

            return entries.Count > 0 ? entries : throw new ServiceException("The anime mapping list is empty.");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new ServiceException("The anime mapping list cannot be reached.", null, ex);
        }
    }

#pragma warning disable CA1707, SA1300 // names as in the list
    private sealed record RawEntry(int? Anilist_id, int? Tvdb_id, RawTmdb? Themoviedb_id, RawSeason? Season, RawSeason? Episode_offset);
#pragma warning restore CA1707, SA1300

    private sealed record RawTmdb(int? Tv, int[]? Movie);

    private sealed record RawSeason(int? Tvdb, int? Tmdb);
}

/// <summary>Finds the TMDB and TVDB titles of an anime, directly or through a direct prequel.</summary>
public static class Targets
{
    public const string Movie = "movie";
    public const string Tv = "tv";

    public static Target? Tmdb(Media media, IReadOnlyDictionary<int, MapEntry> entries)
    {
        var isMovie = media.Format == "MOVIE";
        if (entries.TryGetValue(media.Id, out var own) && (own.TmdbTv > 0 || own.TmdbMovies.Length > 0))
        {
            return own.TmdbMovies.Length > 0 && (isMovie || own.TmdbTv == 0)
                ? new Target(Movie, own.TmdbMovies[0], 0, false)
                : new Target(Tv, own.TmdbTv, own.TmdbSeason, false);
        }

        if (isMovie)
        {
            return null; // a film's prequel is usually the series; requesting that would be wrong
        }

        foreach (var prequel in media.Prequels())
        {
            if (entries.TryGetValue(prequel.Id, out var entry) && entry.TmdbTv > 0)
            {
                return new Target(Tv, entry.TmdbTv, entry.TmdbSeason > 0 ? entry.TmdbSeason + 1 : 0, true);
            }
        }

        return null;
    }

    public static (int TvdbId, int Season)? Tvdb(Media media, IReadOnlyDictionary<int, MapEntry> entries)
    {
        if (entries.TryGetValue(media.Id, out var own) && own.TvdbId > 0)
        {
            return (own.TvdbId, own.TvdbSeason);
        }

        if (media.Format == "MOVIE")
        {
            return null;
        }

        foreach (var prequel in media.Prequels())
        {
            if (entries.TryGetValue(prequel.Id, out var entry) && entry is { TvdbId: > 0, Special: false })
            {
                return (entry.TvdbId, entry.TvdbSeason > 0 ? entry.TvdbSeason + 1 : 0);
            }
        }

        return null;
    }
}
