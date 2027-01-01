using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>
/// One regular season: episodes with a file, and all episodes Sonarr knows (aired or not).
/// Monitored: Sonarr looks for its episodes, or at least waits for the next one.
/// Whole: the season itself is switched on, so later episodes are looked for as well.
/// </summary>
public record SonarrSeason(int Number, int FileCount, int TotalCount, bool Monitored = false, bool Whole = false);

/// <summary>A series. TakesNewSeasons: Sonarr will look for seasons that appear later on its own. Url: its page in Sonarr.</summary>
public record SonarrSeries(int TvdbId, string Title, IReadOnlyList<SonarrSeason> Seasons, int Year = 0, bool Monitored = false, bool TakesNewSeasons = false, string Url = "")
{
    /// <summary>Gets the id in Sonarr; 0 when it is only a search result.</summary>
    public int Id { get; init; }

    /// <summary>Gets a text that changes when files or switches of the series change in Sonarr, its specials included.</summary>
    public string Mark { get; init; } = string.Empty;

    public string FirstAired { get; init; } = string.Empty;

    public string Overview { get; init; } = string.Empty;

    public IReadOnlyList<string> AltTitles { get; init; } = [];

    public IReadOnlyList<string> Genres { get; init; } = [];

    public SonarrSeason? Season(int number) => Seasons.FirstOrDefault(s => s.Number == number);
}

public record SonarrEpisode(int Id, int SeasonNumber, string? AirDate, bool Monitored, int EpisodeNumber = 0, bool HasFile = false);

/// <summary>Address and key of one Sonarr.</summary>
public record SonarrConnection(string BaseUrl, string ApiKey)
{
    public override string ToString() => "Sonarr"; // keep the key out of logs
}

/// <summary>A quality profile in Sonarr.</summary>
public record SonarrProfile(int Id, string Name);

/// <summary>How a new series is added; only the given seasons are monitored.</summary>
public record SonarrAdd(int TvdbId, int ProfileId, string RootFolder, IReadOnlyList<int> Seasons, bool Search);

/// <summary>Talks to Sonarr. Only the methods that say so change anything there.</summary>
public class SonarrClient
{
    private readonly HttpClient _http;

    public SonarrClient(HttpClient http)
    {
        _http = http;
    }

    /// <summary>All series by TVDB id, specials left out.</summary>
    public async Task<IReadOnlyDictionary<int, SonarrSeries>> SeriesAsync(string baseUrl, string apiKey, CancellationToken cancellationToken)
    {
        var raw = await ArrHttp.GetAsync<List<RawSeries>>(_http, "Sonarr", baseUrl, "series", apiKey, cancellationToken).ConfigureAwait(false);
        var result = new Dictionary<int, SonarrSeries>();
        foreach (var series in raw.Where(s => s.TvdbId > 0))
        {
            result[series.TvdbId] = Read(series, baseUrl);
        }

        return result;
    }

    /// <summary>Searches TheTVDB through Sonarr, also for series Sonarr does not have.</summary>
    public async Task<IReadOnlyList<SonarrSeries>> LookupAsync(SonarrConnection sonarr, string term, CancellationToken cancellationToken)
    {
        var raw = await ArrHttp.GetAsync<List<RawSeries>>(_http, "Sonarr", sonarr.BaseUrl, "series/lookup?term=" + Uri.EscapeDataString(term), sonarr.ApiKey, cancellationToken).ConfigureAwait(false);
        return raw.Where(s => s.TvdbId > 0).Select(s => Read(s, sonarr.BaseUrl)).ToList();
    }

    /// <summary>The series with exactly this TVDB id, or null when TheTVDB does not list it.</summary>
    public async Task<SonarrSeries?> LookupAsync(SonarrConnection sonarr, int tvdbId, CancellationToken cancellationToken)
        => (await LookupAsync(sonarr, Term(tvdbId), cancellationToken).ConfigureAwait(false)).FirstOrDefault(s => s.TvdbId == tvdbId);

    public async Task<IReadOnlyList<SonarrEpisode>> EpisodesAsync(SonarrConnection sonarr, int seriesId, CancellationToken cancellationToken)
        => await ArrHttp.GetAsync<List<SonarrEpisode>>(_http, "Sonarr", sonarr.BaseUrl, $"episode?seriesId={seriesId}", sonarr.ApiKey, cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<SonarrProfile>> ProfilesAsync(SonarrConnection sonarr, CancellationToken cancellationToken)
        => await ArrHttp.GetAsync<List<SonarrProfile>>(_http, "Sonarr", sonarr.BaseUrl, "qualityprofile", sonarr.ApiKey, cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<string>> RootFoldersAsync(SonarrConnection sonarr, CancellationToken cancellationToken)
        => (await ArrHttp.GetAsync<List<RawFolder>>(_http, "Sonarr", sonarr.BaseUrl, "rootfolder", sonarr.ApiKey, cancellationToken).ConfigureAwait(false))
            .Select(f => f.Path).OfType<string>().ToList();

    /// <summary>Changes Sonarr: adds a series it does not have.</summary>
    public async Task AddAsync(SonarrConnection sonarr, SonarrAdd add, CancellationToken cancellationToken)
    {
        // Sonarr wants its own lookup document back, with the choices filled in
        var found = await ArrHttp.GetAsync<List<JsonObject>>(_http, "Sonarr", sonarr.BaseUrl, "series/lookup?term=" + Uri.EscapeDataString(Term(add.TvdbId)), sonarr.ApiKey, cancellationToken).ConfigureAwait(false);
        var series = found.FirstOrDefault(s => (int?)s["tvdbId"] == add.TvdbId)
            ?? throw new ServiceException("TheTVDB does not list this series any more.");
        foreach (var season in Seasons(series["seasons"]))
        {
            season["monitored"] = add.Seasons.Contains((int?)season["seasonNumber"] ?? -1);
        }

        series.Remove("id");
        series.Remove("path"); // Sonarr names the folder itself
        series["qualityProfileId"] = add.ProfileId;
        series["rootFolderPath"] = add.RootFolder;
        series["seriesType"] = "standard";
        series["seasonFolder"] = true;
        series["monitored"] = true;
        series["monitorNewItems"] = "all"; // seasons listed later are monitored by themselves

        // "skip" leaves the episodes as their season says
        series["addOptions"] = new JsonObject { ["monitor"] = "skip", ["searchForMissingEpisodes"] = add.Search };
        await ArrHttp.SendAsync(_http, HttpMethod.Post, "Sonarr", sonarr.BaseUrl, "series", sonarr.ApiKey, series, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Changes Sonarr: switches seasons on with all their episodes, and the series itself if it is
    /// off. Its other seasons then stay off, as they did nothing before. Seasons listed
    /// later are monitored from now on. All else stays as it is.
    /// </summary>
    public async Task MonitorSeasonsAsync(SonarrConnection sonarr, int seriesId, IReadOnlyList<int> numbers, CancellationToken cancellationToken)
    {
        // Sonarr replaces the whole document, so send back the one it has now
        var path = string.Create(CultureInfo.InvariantCulture, $"series/{seriesId}");
        var series = await ArrHttp.GetAsync<Dictionary<string, JsonNode?>>(_http, "Sonarr", sonarr.BaseUrl, path, sonarr.ApiKey, cancellationToken).ConfigureAwait(false);
        var wasOff = (bool?)series.GetValueOrDefault("monitored") != true;
        foreach (var season in Seasons(series.GetValueOrDefault("seasons")))
        {
            if (numbers.Contains((int?)season["seasonNumber"] ?? -1))
            {
                season["monitored"] = true;
            }
            else if (wasOff)
            {
                season["monitored"] = false;
            }
        }

        series["monitored"] = true;
        series["monitorNewItems"] = "all";
        await ArrHttp.SendAsync(_http, HttpMethod.Put, "Sonarr", sonarr.BaseUrl, path, sonarr.ApiKey, series, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Changes Sonarr: switches single episodes on or off.</summary>
    public Task MonitorEpisodesAsync(SonarrConnection sonarr, IReadOnlyList<int> ids, bool monitored, CancellationToken cancellationToken)
        => ArrHttp.SendAsync(_http, HttpMethod.Put, "Sonarr", sonarr.BaseUrl, "episode/monitor", sonarr.ApiKey, new { episodeIds = ids, monitored }, cancellationToken);

    /// <summary>Lets Sonarr look for the monitored episodes of a season.</summary>
    public Task SearchSeasonAsync(SonarrConnection sonarr, int seriesId, int season, CancellationToken cancellationToken)
        => ArrHttp.SendAsync(_http, HttpMethod.Post, "Sonarr", sonarr.BaseUrl, "command", sonarr.ApiKey, new { name = "SeasonSearch", seriesId, seasonNumber = season }, cancellationToken);

    private static string Term(int tvdbId) => string.Create(CultureInfo.InvariantCulture, $"tvdb:{tvdbId}");

    private static IEnumerable<JsonObject> Seasons(JsonNode? seasons) => (seasons as JsonArray ?? []).OfType<JsonObject>();

    private static SonarrSeries Read(RawSeries series, string baseUrl)
    {
        var seasons = (series.Seasons ?? [])
            .Where(s => s.SeasonNumber > 0)
            .Select(s => new SonarrSeason(
                s.SeasonNumber,
                s.Statistics?.EpisodeFileCount ?? 0,
                s.Statistics?.TotalEpisodeCount ?? 0,
                series.Monitored && (s.Monitored || s.Statistics?.NextAiring is not null),
                series.Monitored && s.Monitored))
            .ToList();
        return new SonarrSeries(
            series.TvdbId,
            series.Title ?? string.Empty,
            seasons,
            series.Year,
            series.Monitored,
            series.Monitored && series.MonitorNewItems == "all",
            string.IsNullOrEmpty(series.TitleSlug) ? string.Empty : $"{baseUrl.TrimEnd('/')}/series/{series.TitleSlug}")
        {
            Id = series.Id,
            Mark = series.Monitored + string.Join(';', series.Seasons ?? []),
            FirstAired = series.FirstAired is { Length: >= 10 } aired ? aired[..10] : string.Empty,
            Overview = series.Overview ?? string.Empty,
            AltTitles = (series.AlternateTitles ?? []).Select(t => t.Title).Prepend(series.OriginalTitle).OfType<string>().ToList(), // the original title since Sonarr 5
            Genres = series.Genres ?? [],
        };
    }

    private sealed record RawSeries(
        int Id,
        int TvdbId,
        string? Title,
        string? OriginalTitle,
        string? TitleSlug,
        int Year,
        bool Monitored,
        string? MonitorNewItems,
        string? FirstAired,
        string? Overview,
        IReadOnlyList<string>? Genres,
        IReadOnlyList<RawTitle>? AlternateTitles,
        IReadOnlyList<RawSeason>? Seasons);

    private sealed record RawTitle(string? Title);

    private sealed record RawFolder(string? Path);

    private sealed record RawSeason(int SeasonNumber, bool Monitored, RawStatistics? Statistics);

    private sealed record RawStatistics(string? NextAiring, int EpisodeFileCount, int TotalEpisodeCount, int EpisodeCount);
}
