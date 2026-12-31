namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>A film in Radarr, with every title Radarr knows for it. Url: its page in Radarr.</summary>
public record RadarrMovie(int TmdbId, IReadOnlyList<string> Titles, int Year, bool Monitored, bool HasFile, string Url = "");

/// <summary>Reads films from Radarr. It never changes anything there.</summary>
public class RadarrClient
{
    private readonly HttpClient _http;

    public RadarrClient(HttpClient http)
    {
        _http = http;
    }

    public async Task<IReadOnlyList<RadarrMovie>> MoviesAsync(string baseUrl, string apiKey, CancellationToken cancellationToken)
    {
        var raw = await ArrHttp.GetAsync<List<RawMovie>>(_http, "Radarr", baseUrl, "movie", apiKey, cancellationToken).ConfigureAwait(false);
        return raw
            .Where(m => m.TmdbId > 0)
            .Select(m => new RadarrMovie(
                m.TmdbId,
                new[] { m.Title, m.OriginalTitle }.Concat((m.AlternateTitles ?? []).Select(t => t.Title)).OfType<string>().Distinct().ToList(),
                m.Year,
                m.Monitored,
                m.HasFile,
                $"{baseUrl.TrimEnd('/')}/movie/{m.TmdbId}"))
            .ToList();
    }

    private sealed record RawMovie(int TmdbId, string? Title, string? OriginalTitle, IReadOnlyList<RawTitle>? AlternateTitles, int Year, bool Monitored, bool HasFile);

    private sealed record RawTitle(string? Title);
}
