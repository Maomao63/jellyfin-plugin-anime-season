using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jellyfin.Plugin.AnimeSeason.Core;
using Jellyfin.Plugin.AnimeSeason.Services;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.AnimeSeason.Api;

/// <summary>The API behind the tab and the settings page. Answers never contain a key.</summary>
[ApiController]
[Route("AnimeSeason")]
[Authorize]
public class AnimeSeasonController : ControllerBase
{
    // Claim that holds the Jellyfin user id (InternalClaimTypes.UserId)
    private const string UserIdClaim = "Jellyfin-UserId";
    private const string AdministratorRole = "Administrator";

    // Jellyfin's own serializer writes PascalCase
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly SeasonPage _page;
    private readonly RequestService _requests;
    private readonly SeerrClient _seerr;
    private readonly ArrStatus _arr;
    private readonly SonarrRequests _direct;
    private readonly SonarrClient _sonarr;
    private readonly FinishRunner _finish;
    private readonly SettingsStore _settings;
    private readonly ILogger<AnimeSeasonController> _logger;

    public AnimeSeasonController(
        SeasonPage page,
        RequestService requests,
        SeerrClient seerr,
        ArrStatus arr,
        SonarrRequests direct,
        SonarrClient sonarr,
        FinishRunner finish,
        SettingsStore settings,
        ILogger<AnimeSeasonController> logger)
    {
        _page = page;
        _requests = requests;
        _seerr = seerr;
        _arr = arr;
        _direct = direct;
        _sonarr = sonarr;
        _finish = finish;
        _settings = settings;
        _logger = logger;
    }

    private bool IsAdmin => User.IsInRole(AdministratorRole);

    private SeerrConnection Seerr => _settings.Current.Seerr ?? throw new ServiceException("Seerr is not set up.");

    /// <summary>The last, the current and the next season.</summary>
    [HttpGet("Seasons")]
    public Task<ActionResult> GetSeasons(CancellationToken cancellationToken) => AnswerAsync(async () =>
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var isAdmin = IsAdmin;
        var view = await _page.LoadAsync(userId, _settings.Current.MayRequestInSonarr(userId, isAdmin), cancellationToken).ConfigureAwait(false);
        if (!isAdmin)
        {
            view = view.WithoutArrLinks();
        }

        return Json(new
        {
            isAdmin,
            finishEnabled = isAdmin && _settings.Current.FinishEnabled,
            view.Seerr,
            view.SeriesVia,
            view.CanRequestFilms,
            view.Warnings,
            view.Resolving,
            view.Seasons,
        });
    });

    /// <summary>The seasons of a series and whether they can still be requested.</summary>
    [HttpGet("Series/{tmdbId:int}")]
    public Task<ActionResult> GetSeries([FromRoute] int tmdbId, CancellationToken cancellationToken)
        => AnswerAsync(async () => Json(await _seerr.SeasonsAsync(Seerr, tmdbId, cancellationToken).ConfigureAwait(false)));

    [HttpGet("Search")]
    public Task<ActionResult> Search([FromQuery] string? query, CancellationToken cancellationToken) => AnswerAsync(async () =>
        string.IsNullOrWhiteSpace(query) || query.Length > 200
            ? Json(Array.Empty<SeerrHit>())
            : Json(await _seerr.SearchAsync(Seerr, query.Trim(), cancellationToken).ConfigureAwait(false)));

    /// <summary>Requests a title for the signed-in user.</summary>
    [HttpPost("Requests")]
    public Task<ActionResult> CreateRequest([FromBody] RequestInput input) => AnswerAsync(async () =>
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var outcome = await _requests.SubmitAsync(userId, input).ConfigureAwait(false);
        _arr.Forget();
        _logger.LogInformation("Anime Season: request {Type} {TmdbId}: {Message}", input.MediaType == Targets.Movie ? "movie" : "tv", input.TmdbId, outcome.Message);
        return Json(outcome);
    });

    /// <summary>The series in Sonarr or on TheTVDB for an anime, with its seasons.</summary>
    [HttpGet("Sonarr/Match")]
    public Task<ActionResult> MatchSeries([FromQuery] int aniListId, [FromQuery] int tvdbId, CancellationToken cancellationToken) => DirectAsync(async _ =>
    {
        var match = await _direct.MatchAsync(aniListId, tvdbId, cancellationToken).ConfigureAwait(false);
        _arr.Forget(); // the card must not fall behind what the dialog shows
        return Json(IsAdmin ? match : match with { Series = WithoutLink(match.Series) });
    });

    [HttpGet("Sonarr/Search")]
    public Task<ActionResult> SearchSeries([FromQuery] string? query, CancellationToken cancellationToken) => DirectAsync(async _ =>
        string.IsNullOrWhiteSpace(query) || query.Length > 200
            ? Json(Array.Empty<SeriesInfo>())
            : Json((await _direct.SearchAsync(query.Trim(), cancellationToken).ConfigureAwait(false)).Select(WithoutLink)));

    /// <summary>Adds a series to Sonarr, or switches seasons on there.</summary>
    [HttpPost("Sonarr/Requests")]
    public Task<ActionResult> RequestSeries([FromBody] DirectInput input) => DirectAsync(async userId =>
    {
        var outcome = await _direct.SubmitAsync(input).ConfigureAwait(false);
        _arr.Forget();
        _logger.LogInformation("Anime Season: Sonarr request by {User}, TVDB {TvdbId}, seasons {Seasons}: {Message}", userId, input.TvdbId, string.Join(",", input.Seasons ?? []), outcome.Message);
        return Json(outcome);
    });

    /// <summary>The quality profiles and root folders to choose from.</summary>
    [HttpGet("Sonarr/Options")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public Task<ActionResult> GetSonarrOptions(CancellationToken cancellationToken) => AnswerAsync(async () =>
    {
        var sonarr = _settings.Current.Sonarr ?? throw new ServiceException("Sonarr is not set up in the plugin settings yet.");
        return Json(new
        {
            profiles = await _sonarr.ProfilesAsync(sonarr, cancellationToken).ConfigureAwait(false),
            folders = await _sonarr.RootFoldersAsync(sonarr, cancellationToken).ConfigureAwait(false),
        });
    });

    [HttpGet("Settings")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult GetSettings() => Json(_settings.View());

    [HttpPost("Settings")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public Task<ActionResult> SaveSettings([FromBody] SettingsInput input) => AnswerAsync(() =>
    {
        _settings.Save(input);
        return Task.FromResult<ActionResult>(Json(_settings.View()));
    });

    /// <summary>The Sonarr and Radarr servers set up in Seerr.</summary>
    [HttpGet("Targets")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public Task<ActionResult> GetTargets(CancellationToken cancellationToken) => AnswerAsync(async () => Json(new
    {
        sonarr = (await _seerr.ServersAsync(Seerr, "sonarr", cancellationToken).ConfigureAwait(false)).Where(s => !s.Is4k),
        radarr = (await _seerr.ServersAsync(Seerr, "radarr", cancellationToken).ConfigureAwait(false)).Where(s => !s.Is4k),
    }));

    [HttpPost("FinishRun")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public Task<ActionResult> RunFinish() => AnswerAsync(async () =>
    {
        // Goes on when the page is closed
        var summary = await _finish.RunAsync(CancellationToken.None).ConfigureAwait(false);
        FinishTask.Log(_logger, summary);
        return Json(summary);
    });

    [HttpGet("client.js")]
    [AllowAnonymous]
    public ActionResult GetScript() => Resource("application/javascript", "texts.js", "season.js");

    /// <summary>The translations alone, for the settings page.</summary>
    [HttpGet("texts.js")]
    [AllowAnonymous]
    public ActionResult GetTexts() => Resource("application/javascript", "texts.js");

    [HttpGet("client.css")]
    [AllowAnonymous]
    public ActionResult GetStyle() => Resource("text/css", "season.css");

    private static ContentResult Json<T>(T value, int status = StatusCodes.Status200OK)
        => new() { Content = JsonSerializer.Serialize(value, s_json), ContentType = "application/json; charset=utf-8", StatusCode = status };

    private static SeriesInfo? WithoutLink(SeriesInfo? series) => series is null ? null : series with { Url = null };

    /// <summary>For users who may request in Sonarr; hands over their id.</summary>
    private Task<ActionResult> DirectAsync(Func<Guid, Task<ActionResult>> action) => AnswerAsync(async () =>
        !TryGetUserId(out var userId) ? Unauthorized()
            : !_settings.Current.MayRequestInSonarr(userId, IsAdmin) ? Forbid()
            : await action(userId).ConfigureAwait(false));

    /// <summary>Turns expected failures into a readable message.</summary>
    private async Task<ActionResult> AnswerAsync(Func<Task<ActionResult>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (ServiceException ex)
        {
            _logger.LogWarning("Anime Season: {Message}", ex.Message);
            return Json(new { message = ex.Message }, StatusCodes.Status422UnprocessableEntity);
        }
    }

    private ContentResult Resource(string contentType, params string[] names)
    {
        var text = new StringBuilder();
        foreach (var name in names)
        {
            using var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("Jellyfin.Plugin.AnimeSeason.Web." + name)!);
            text.AppendLine(reader.ReadToEnd());
        }

        Response.Headers.CacheControl = "public, max-age=3600";
        return new ContentResult { Content = text.ToString(), ContentType = contentType + "; charset=utf-8" };
    }

    private bool TryGetUserId(out Guid userId)
        => Guid.TryParse(User.FindFirst(UserIdClaim)?.Value, out userId) && userId != Guid.Empty;
}
