using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>
/// Reads anime from the public AniList GraphQL API (no account needed) and caches seasons,
/// so page views cost at most a few requests every few hours.
/// </summary>
public class AniListClient
{
    private const string Endpoint = "https://graphql.anilist.co/";
    private const int PerPage = 50;
    private const int MaxPages = 4; // the 200 most popular titles of a season are plenty
    private const int MaxRetries = 3;
    private const int MaxPrequelSteps = 6;

    private const string SeasonQuery = """
        query ($season: MediaSeason, $year: Int, $page: Int, $perPage: Int) {
          Page(page: $page, perPage: $perPage) {
            pageInfo { hasNextPage }
            media(season: $season, seasonYear: $year, type: ANIME, isAdult: false, sort: POPULARITY_DESC) {
              id idMal format status episodes genres averageScore siteUrl
              description(asHtml: false)
              title { romaji english native }
              synonyms
              coverImage { extraLarge large color }
              startDate { year month day }
              endDate { year month day }
              studios(isMain: true) { nodes { name } }
              relations { edges { relationType node { id type format episodes } } }
            }
          }
        }
        """;

    private const string MediaQuery = """
        query ($ids: [Int], $page: Int, $perPage: Int) {
          Page(page: $page, perPage: $perPage) {
            pageInfo { hasNextPage }
            media(id_in: $ids, type: ANIME) {
              id idMal format status episodes siteUrl
              title { romaji english native }
              synonyms
              startDate { year month day }
              endDate { year month day }
              relations { edges { relationType node { id type format episodes } } }
            }
          }
        }
        """;

    private static readonly TimeSpan s_ttl = TimeSpan.FromHours(3);
    private static readonly TimeSpan s_staleFor = TimeSpan.FromDays(7); // shown that long while a new answer is fetched
    private static readonly TimeSpan s_pauseAfterFailure = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan s_maxWait = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(20);

    private readonly HttpClient _http;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<Season, (IReadOnlyList<Media> Media, DateTimeOffset Fetched)> _cache = new();
    private readonly ConcurrentDictionary<Season, Task> _behind = new(); // refreshes in the background
    private readonly ConcurrentDictionary<Season, DateTimeOffset> _failed = new();
    private readonly ConcurrentDictionary<int, (Media? Media, DateTimeOffset Fetched)> _prequels = new();
    private long _prequelsFailed; // UTC ticks

    public AniListClient(HttpClient http, TimeProvider time)
    {
        _http = http;
        _time = time;
    }

    /// <summary>
    /// The anime of a season, most popular first. An answer that is out of date is returned at once
    /// and refreshed in the background. A failed refresh falls back to the last good answer.
    /// </summary>
    public async Task<IReadOnlyList<Media>> SeasonAsync(Season season, CancellationToken cancellationToken)
    {
        if (_cache.TryGetValue(season, out var last) && _time.GetUtcNow() - last.Fetched is var age && age < s_staleFor)
        {
            if (age >= s_ttl && (!_behind.TryGetValue(season, out var running) || running.IsCompleted))
            {
                _behind[season] = Task.Run(
                    async () =>
                    {
                        try
                        {
                            await RefreshAsync(season, CancellationToken.None).ConfigureAwait(false);
                        }
                        catch (ServiceException)
                        {
                            // the last answer stays
                        }
                    },
                    CancellationToken.None);
            }

            return last.Media;
        }

        return await RefreshAsync(season, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<Media>> RefreshAsync(Season season, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _time.GetUtcNow();
            var known = _cache.TryGetValue(season, out var cached);
            if (known && now - cached.Fetched < s_ttl)
            {
                return cached.Media;
            }

            if (_failed.TryGetValue(season, out var failedAt) && now - failedAt < s_pauseAfterFailure)
            {
                return known ? cached.Media : throw new ServiceException("AniList cannot be reached right now.");
            }

            try
            {
                var media = await FetchSeasonAsync(season, cancellationToken).ConfigureAwait(false);
                _cache[season] = (media, _time.GetUtcNow());
                _failed.TryRemove(season, out _);
                return media;
            }
            catch (ServiceException)
            {
                _failed[season] = _time.GetUtcNow();
                if (known)
                {
                    return cached.Media;
                }

                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The anime with the given AniList ids, not cached.</summary>
    public async Task<IReadOnlyList<Media>> MediaAsync(IReadOnlyCollection<int> ids, CancellationToken cancellationToken)
    {
        var all = new List<Media>();
        foreach (var block in ids.Chunk(PerPage))
        {
            var page = await QueryAsync(MediaQuery, new { ids = block, page = 1, perPage = PerPage }, cancellationToken).ConfigureAwait(false);
            all.AddRange(page.Media ?? []);
        }

        return all;
    }

    /// <summary>
    /// The given anime plus their prequels, step by step back. Prequels are cached, and after a
    /// failure AniList gets a pause.
    /// </summary>
    public async Task<IReadOnlyDictionary<int, Media>> WithPrequelsAsync(IReadOnlyCollection<Media> media, CancellationToken cancellationToken)
    {
        var all = media.DistinctBy(m => m.Id).ToDictionary(m => m.Id);
        var frontier = media;
        for (var step = 0; step < MaxPrequelSteps && frontier.Count > 0; step++)
        {
            var need = frontier.SelectMany(m => m.Prequels()).Select(p => p.Id).Distinct().Where(id => !all.ContainsKey(id)).ToList();
            var now = _time.GetUtcNow();
            var ask = need.Where(id => !_prequels.TryGetValue(id, out var known) || now - known.Fetched >= s_ttl).Order().ToList();
            if (ask.Count > 0)
            {
                if (now.UtcTicks - Interlocked.Read(ref _prequelsFailed) < s_pauseAfterFailure.Ticks)
                {
                    throw new ServiceException("AniList cannot be reached right now.");
                }

                Dictionary<int, Media> found;
                try
                {
                    found = (await MediaAsync(ask, cancellationToken).ConfigureAwait(false)).ToDictionary(m => m.Id);
                }
                catch (ServiceException)
                {
                    Interlocked.Exchange(ref _prequelsFailed, _time.GetUtcNow().UtcTicks);
                    throw;
                }

                foreach (var id in ask)
                {
                    _prequels[id] = (found.GetValueOrDefault(id), now); // remember unknown ids too
                }
            }

            frontier = need.Select(id => _prequels[id].Media).OfType<Media>().ToList();
            foreach (var m in frontier)
            {
                all[m.Id] = m;
            }
        }

        return all;
    }

    private async Task<IReadOnlyList<Media>> FetchSeasonAsync(Season season, CancellationToken cancellationToken)
    {
        var all = new List<Media>();
        for (var number = 1; number <= MaxPages; number++)
        {
            var variables = new { season = season.Name, year = season.Year, page = number, perPage = PerPage };
            var page = await QueryAsync(SeasonQuery, variables, cancellationToken).ConfigureAwait(false);
            all.AddRange(page.Media ?? []);
            if (page.PageInfo?.HasNextPage != true)
            {
                break;
            }
        }

        return all;
    }

    private async Task<PageData> QueryAsync(string query, object variables, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(s_timeout);
            TimeSpan wait;
            try
            {
                using var response = await _http.PostAsJsonAsync(Endpoint, new { query, variables }, timeout.Token).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    var answer = await response.Content.ReadFromJsonAsync<Answer>(timeout.Token).ConfigureAwait(false);
                    if (answer?.Errors is { Count: > 0 } errors)
                    {
                        throw new ServiceException("AniList reports an error: " + errors[0].Message);
                    }

                    return answer?.Data?.Page ?? throw new ServiceException("AniList sent an empty answer.");
                }

                if (response.StatusCode != HttpStatusCode.TooManyRequests || attempt >= MaxRetries)
                {
                    throw new ServiceException($"AniList answered with error {(int)response.StatusCode}.", (int)response.StatusCode);
                }

                wait = response.Headers.RetryAfter?.Delta ?? s_maxWait;
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException
                || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                throw new ServiceException("AniList cannot be reached.", null, ex);
            }

            await Task.Delay(wait < s_maxWait ? wait : s_maxWait, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed record Answer(AnswerData? Data, IReadOnlyList<AnswerError>? Errors);

    private sealed record AnswerData(PageData? Page);

    private sealed record AnswerError(string? Message);

    private sealed record PageInfo(bool HasNextPage);

    private sealed record PageData(PageInfo? PageInfo, IReadOnlyList<Media>? Media);
}
