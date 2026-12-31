using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>Address and key of Seerr. The key acts as Seerr's first administrator.</summary>
public record SeerrConnection(string BaseUrl, string ApiKey)
{
    public override string ToString() => "Seerr"; // keep the key out of logs
}

public record SeerrUser(int Id, long Permissions);

/// <summary>A season on TMDB; Requestable is false when it is already there or requested.</summary>
public record SeerrSeason(int Number, string Name, int Episodes, bool Requestable);

public record SeerrHit(string MediaType, int TmdbId, string Title, int Year, string? Poster);

/// <summary>A Sonarr or Radarr server set up in Seerr, with the folder and profile to use for anime.</summary>
public record SeerrServer(int Id, string Name, bool Is4k, int ProfileId, string RootFolder);

/// <summary>
/// What Seerr gets to create or change a request. Is4k is always sent: without it Seerr silently
/// ignores the server and uses its default one.
/// </summary>
public record SeerrRequestBody
{
    public string? MediaType { get; init; }

    public int? MediaId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public bool Is4k { get; init; }

    public IReadOnlyList<int>? Seasons { get; init; }

    public int? UserId { get; init; }

    public int? ServerId { get; init; }

    public int? ProfileId { get; init; }

    public string? RootFolder { get; init; }

    public SeerrRequestBody WithTarget(SeerrServer server)
        => this with { ServerId = server.Id, ProfileId = server.ProfileId, RootFolder = server.RootFolder };
}

/// <summary>A request Seerr has just created.</summary>
public record SeerrCreated(int Id, bool Pending, IReadOnlyList<int> Seasons);

/// <summary>Seerr answered, but did not do what was asked. Detail is Seerr's own English text.</summary>
public class SeerrRefusedException : ServiceException
{
    public SeerrRefusedException(int status, string detail)
        : base($"Seerr answered with error {status}.", status)
    {
        Detail = detail;
    }

    public string Detail { get; }
}

/// <summary>Talks to Seerr's API (checked against 3.5.2).</summary>
public class SeerrClient
{
    // MediaRequestStatus and MediaStatus in Seerr
    private const int RequestPending = 1;
    private const int RequestDeclined = 3;
    private const int RequestCompleted = 5;
    private const int MediaUnknown = 1;
    private const int MediaDeleted = 7;

    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(30);

    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _http;

    public SeerrClient(HttpClient http)
    {
        _http = http;
    }

    /// <summary>The Seerr account linked to a Jellyfin user, or null.</summary>
    public async Task<SeerrUser?> FindUserAsync(SeerrConnection connection, Guid jellyfinUserId, CancellationToken cancellationToken)
    {
        try
        {
            return await GetAsync<SeerrUser>(connection, $"user/jellyfin/{jellyfinUserId:N}", cancellationToken).ConfigureAwait(false);
        }
        catch (SeerrRefusedException ex) when (ex.Status == (int)HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<SeerrSeason>> SeasonsAsync(SeerrConnection connection, int tmdbId, CancellationToken cancellationToken)
    {
        var show = await GetAsync<Show>(connection, $"tv/{tmdbId}", cancellationToken).ConfigureAwait(false);
        var taken = (show.MediaInfo?.Requests ?? [])
            .Where(r => !r.Is4k && r.Status is not (RequestDeclined or RequestCompleted))
            .SelectMany(r => Numbers(r.Seasons))
            .Concat((show.MediaInfo?.Seasons ?? []).Where(s => s.Status is not (0 or MediaUnknown or MediaDeleted)).Select(s => s.SeasonNumber))
            .ToHashSet();
        return (show.Seasons ?? [])
            .Where(s => s.SeasonNumber > 0)
            .Select(s => new SeerrSeason(s.SeasonNumber, s.Name ?? $"Season {s.SeasonNumber}", s.EpisodeCount, !taken.Contains(s.SeasonNumber)))
            .ToList();
    }

    public async Task<IReadOnlyList<SeerrHit>> SearchAsync(SeerrConnection connection, string query, CancellationToken cancellationToken)
    {
        var answer = await GetAsync<SearchPage>(connection, "search?query=" + Uri.EscapeDataString(query), cancellationToken).ConfigureAwait(false);
        return (answer.Results ?? [])
            .Where(r => r.MediaType is Targets.Movie or Targets.Tv)
            .Select(r => new SeerrHit(r.MediaType!, r.Id, r.Name ?? r.Title ?? string.Empty, YearOf(r.FirstAirDate ?? r.ReleaseDate), r.PosterPath))
            .ToList();
    }

    /// <param name="connection">Seerr.</param>
    /// <param name="kind">"sonarr" or "radarr".</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public async Task<IReadOnlyList<SeerrServer>> ServersAsync(SeerrConnection connection, string kind, CancellationToken cancellationToken)
    {
        var servers = await GetAsync<List<Server>>(connection, "service/" + kind, cancellationToken).ConfigureAwait(false);
        return servers
            .Select(s => new SeerrServer(
                s.Id,
                s.Name ?? string.Empty,
                s.Is4k,
                s.ActiveAnimeProfileId is > 0 ? s.ActiveAnimeProfileId.Value : s.ActiveProfileId,
                string.IsNullOrEmpty(s.ActiveAnimeDirectory) ? s.ActiveDirectory ?? string.Empty : s.ActiveAnimeDirectory))
            .ToList();
    }

    /// <summary>Creates a request, as the given account or (null) as administrator.</summary>
    public async Task<SeerrCreated> CreateAsync(SeerrConnection connection, SeerrRequestBody body, int? asUser, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(connection, HttpMethod.Post, "request", body, asUser, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.Created)
        {
            throw await RefusedAsync(response, cancellationToken).ConfigureAwait(false); // e.g. 202 "No seasons available"
        }

        var created = await ReadAsync<Request>(response, cancellationToken).ConfigureAwait(false);
        return new SeerrCreated(created.Id, created.Status == RequestPending, Numbers(created.Seasons));
    }

    /// <summary>Changes a pending request as administrator.</summary>
    public async Task ChangeAsync(SeerrConnection connection, int requestId, SeerrRequestBody body, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(connection, HttpMethod.Put, $"request/{requestId}", body, null, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw await RefusedAsync(response, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Deletes a request as administrator.</summary>
    public async Task DeleteAsync(SeerrConnection connection, int requestId, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(connection, HttpMethod.Delete, $"request/{requestId}", null, null, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw await RefusedAsync(response, cancellationToken).ConfigureAwait(false);
        }
    }

    private static IReadOnlyList<int> Numbers(IReadOnlyList<RequestSeason>? seasons) => (seasons ?? []).Select(s => s.SeasonNumber).ToList();

    private static int YearOf(string? date) => date?.Length >= 4 && int.TryParse(date.AsSpan(0, 4), out var year) ? year : 0;

    private static async Task<SeerrRefusedException> RefusedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var detail = string.Empty;
        try
        {
            detail = (await response.Content.ReadFromJsonAsync<Problem>(s_json, cancellationToken).ConfigureAwait(false))?.Message ?? string.Empty;
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException or NotSupportedException)
        {
            // no readable reason
        }

        return new SeerrRefusedException((int)response.StatusCode, detail);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(s_json, cancellationToken).ConfigureAwait(false)
                ?? throw new ServiceException("Seerr sent an empty answer.");
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException or NotSupportedException)
        {
            throw new ServiceException("The answer from Seerr cannot be read.", null, ex);
        }
    }

    private async Task<T> GetAsync<T>(SeerrConnection connection, string path, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(s_timeout);
        try
        {
            using var response = await SendAsync(connection, HttpMethod.Get, path, null, null, timeout.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode
                ? await ReadAsync<T>(response, timeout.Token).ConfigureAwait(false)
                : throw await RefusedAsync(response, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ServiceException("Seerr does not answer.", null, ex);
        }
    }

    private async Task<HttpResponseMessage> SendAsync(SeerrConnection connection, HttpMethod method, string path, SeerrRequestBody? body, int? asUser, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(connection.BaseUrl.TrimEnd('/') + "/api/v1/" + path, UriKind.Absolute, out var address) || !address.Scheme.StartsWith("http", StringComparison.Ordinal))
        {
            throw new ServiceException("The address of Seerr is not valid.");
        }

        using var request = new HttpRequestMessage(method, address);
        request.Headers.TryAddWithoutValidation("X-Api-Key", connection.ApiKey);
        if (asUser is not null)
        {
            request.Headers.TryAddWithoutValidation("X-API-User", asUser.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: s_json);
        }

        try
        {
            return await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new ServiceException("Seerr cannot be reached.", null, ex);
        }
    }

    private sealed record Problem(string? Message);

    private sealed record RequestSeason(int SeasonNumber);

    private sealed record Request(int Id, int Status, bool Is4k, IReadOnlyList<RequestSeason>? Seasons);

    private sealed record ShowSeason(int SeasonNumber, string? Name, int EpisodeCount);

    private sealed record MediaSeason(int SeasonNumber, int Status);

    private sealed record MediaInfo(IReadOnlyList<MediaSeason>? Seasons, IReadOnlyList<Request>? Requests);

    private sealed record Show(IReadOnlyList<ShowSeason>? Seasons, MediaInfo? MediaInfo);

    private sealed record SearchHit(string? MediaType, int Id, string? Name, string? Title, string? FirstAirDate, string? ReleaseDate, string? PosterPath);

    private sealed record SearchPage(IReadOnlyList<SearchHit>? Results);

    private sealed record Server(int Id, string? Name, bool Is4k, int ActiveProfileId, string? ActiveDirectory, int? ActiveAnimeProfileId, string? ActiveAnimeDirectory);
}
