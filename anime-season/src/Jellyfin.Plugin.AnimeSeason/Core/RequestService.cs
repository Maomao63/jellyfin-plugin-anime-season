using System.Collections.Concurrent;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>What requests need from the settings; the server ids are null until chosen.</summary>
public record RequestSettings(SeerrConnection Connection, int? SonarrServerId, int? RadarrServerId);

/// <summary>MediaType is "movie" or "tv"; Seasons only for series.</summary>
public record RequestInput(
    [property: JsonPropertyName("mediaType")] string? MediaType,
    [property: JsonPropertyName("tmdbId")] int TmdbId,
    [property: JsonPropertyName("seasons")] IReadOnlyList<int>? Seasons);

/// <summary>The result, with a German text for the page.</summary>
public record RequestOutcome(bool Ok, string Message);

/// <summary>
/// Requests a title in Seerr so that it lands on the chosen anime server.
/// Seerr takes a server only from accounts with "advanced requests" and silently uses its
/// default server otherwise, hence the three ways below.
/// </summary>
public class RequestService
{
    // Permission bits in Seerr
    private const long Admin = 2;
    private const long ManageRequests = 16;
    private const long AutoApprove = 128;
    private const long AutoApproveMovie = 256;
    private const long AutoApproveTv = 512;
    private const long RequestAdvanced = 8192;

    private static readonly TimeSpan s_timeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan s_withdrawTimeout = TimeSpan.FromSeconds(30);

    private readonly SeerrClient _seerr;
    private readonly Func<RequestSettings?> _settings;
    private readonly ConcurrentDictionary<(Guid, string, int), SemaphoreSlim> _locks = new();

    public RequestService(SeerrClient seerr, Func<RequestSettings?> settings)
    {
        _seerr = seerr;
        _settings = settings;
    }

    /// <summary>
    /// Not cancellable on purpose: closing the page must not leave a request without its server.
    /// </summary>
    public async Task<RequestOutcome> SubmitAsync(Guid jellyfinUserId, RequestInput input)
    {
        var isMovie = input.MediaType == Targets.Movie;
        var seasons = isMovie ? null : (input.Seasons ?? []).Distinct().Order().ToList();
        if ((!isMovie && input.MediaType != Targets.Tv) || input.TmdbId <= 0 || (seasons is not null && (seasons.Count == 0 || seasons[0] <= 0)))
        {
            return new RequestOutcome(false, "The request is incomplete.");
        }

        if (_settings() is not { } settings)
        {
            return new RequestOutcome(false, "Seerr is not set up.");
        }

        var gate = _locks.GetOrAdd((jellyfinUserId, input.MediaType!, input.TmdbId), _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            using var timeout = new CancellationTokenSource(s_timeout);
            var body = new SeerrRequestBody { MediaType = input.MediaType, MediaId = input.TmdbId, Seasons = seasons };
            return await RequestAsync(settings, jellyfinUserId, isMovie, body, timeout.Token).ConfigureAwait(false);
        }
        catch (SeerrRefusedException ex)
        {
            return new RequestOutcome(false, Translate(ex));
        }
        catch (ServiceException ex)
        {
            return new RequestOutcome(false, ex.Message);
        }
        catch (OperationCanceledException)
        {
            return new RequestOutcome(false, "Seerr did not answer in time. Please check in Seerr whether the request arrived.");
        }
        finally
        {
            gate.Release();
        }
    }

    private static string Translate(SeerrRefusedException refused) => refused switch
    {
        { Status: 202 } => "This season is already requested or available.",
        { Status: 409 } => "This title is already requested.",
        { Status: 403 } when refused.Detail.Contains("Quota", StringComparison.OrdinalIgnoreCase) => "You have reached your request limit in Seerr.",
        { Status: 403 } when refused.Detail.Contains("blocklisted", StringComparison.OrdinalIgnoreCase) => "This title is blocked in Seerr.",
        { Status: 403 } => "Your Seerr account may not request this.",
        _ => refused.Message,
    };

    private static RequestOutcome Done(SeerrCreated created)
        => new(true, created.Pending ? "Requested, waiting for approval in Seerr." : "Requested.");

    private async Task<RequestOutcome> RequestAsync(RequestSettings settings, Guid jellyfinUserId, bool isMovie, SeerrRequestBody body, CancellationToken cancellationToken)
    {
        var connection = settings.Connection;
        var user = await _seerr.FindUserAsync(connection, jellyfinUserId, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return new RequestOutcome(false, "No Seerr account is linked to your Jellyfin account.");
        }

        // Read fresh every time: with an unknown server Seerr would silently use its default one.
        var wanted = isMovie ? settings.RadarrServerId : settings.SonarrServerId;
        var server = wanted is null
            ? null
            : (await _seerr.ServersAsync(connection, isMovie ? "radarr" : "sonarr", cancellationToken).ConfigureAwait(false)).FirstOrDefault(s => s.Id == wanted && !s.Is4k);
        if (server is null)
        {
            return new RequestOutcome(false, "The target for requests is not set or missing in Seerr. Please check the plugin settings.");
        }

        bool Has(long permission) => (user.Permissions & permission) != 0;
        if (Has(Admin) || Has(ManageRequests) || Has(RequestAdvanced))
        {
            return Done(await _seerr.CreateAsync(connection, body.WithTarget(server), user.Id, cancellationToken).ConfigureAwait(false));
        }

        if (Has(AutoApprove) || Has(isMovie ? AutoApproveMovie : AutoApproveTv))
        {
            // Would be approved at once, before a server could be added. Seerr still checks the
            // account's own rights and quota because of UserId.
            return Done(await _seerr.CreateAsync(connection, body.WithTarget(server) with { UserId = user.Id }, null, cancellationToken).ConfigureAwait(false));
        }

        var created = await _seerr.CreateAsync(connection, body, user.Id, cancellationToken).ConfigureAwait(false);
        try
        {
            var change = new SeerrRequestBody { MediaType = body.MediaType, Seasons = created.Seasons.Count > 0 ? created.Seasons : body.Seasons }.WithTarget(server);
            await _seerr.ChangeAsync(connection, created.Id, change, cancellationToken).ConfigureAwait(false);
            return Done(created);
        }
        catch (Exception ex) when (ex is ServiceException or OperationCanceledException)
        {
            return await WithdrawAsync(connection, created.Id).ConfigureAwait(false);
        }
    }

    private async Task<RequestOutcome> WithdrawAsync(SeerrConnection connection, int requestId)
    {
        using var timeout = new CancellationTokenSource(s_withdrawTimeout);
        try
        {
            await _seerr.DeleteAsync(connection, requestId, timeout.Token).ConfigureAwait(false);
            return new RequestOutcome(false, "The anime target could not be set, so the request was withdrawn. Please try again later.");
        }
        catch (Exception ex) when (ex is ServiceException or OperationCanceledException)
        {
            return new RequestOutcome(false, $"The anime target could not be set and request {requestId} could not be withdrawn. Please check in Seerr.");
        }
    }
}
