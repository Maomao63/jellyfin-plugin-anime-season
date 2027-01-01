using System.Net;
using Jellyfin.Plugin.AnimeSeason.Core;
using Xunit;

namespace AnimeSeason.Tests;

public class ArrStatusTests
{
    private const string Sonarr = "GET /s/api/v3/series";
    private const string Radarr = "GET /r/api/v3/movie";
    private readonly FakeTime _time = new(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeHttp _http = new();
    private readonly ArrStatus _status;
    private ArrSettings _settings = new("http://arr/s", "sonarrkey", "http://arr/r", "radarrkey");

    public ArrStatusTests()
    {
        _http.On(Sonarr, """
            [{"tvdbId":400,"title":"A","monitored":true,"seasons":[{"seasonNumber":1,"monitored":false},{"seasonNumber":2,"monitored":true}]},
             {"tvdbId":401,"title":"B","monitored":false,"seasons":[{"seasonNumber":1,"monitored":true}]}]
            """);
        _http.On(Radarr, """
            [{"tmdbId":7,"title":"Der Film","originalTitle":"映画","alternateTitles":[{"title":"The Movie"}],"year":2026,"monitored":true,"hasFile":false},
             {"tmdbId":0,"title":"without TMDB"}]
            """);
        _status = new ArrStatus(new SonarrClient(_http.Client), new RadarrClient(_http.Client), () => _settings, _time);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reads_what_is_monitored()
    {
        var arr = await _status.LoadAsync(Ct);

        Assert.Equal([false, true], arr.Series[400].Seasons.Select(s => s.Monitored));
        Assert.False(arr.Series[401].Seasons[0].Monitored); // the whole series is paused
        var film = Assert.Single(arr.Films);
        Assert.Equal((7, true, false, 2026), (film.TmdbId, film.Monitored, film.HasFile, film.Year));
        Assert.Equal(["Der Film", "映画", "The Movie"], film.Titles);
        Assert.Empty(arr.Warnings);
        Assert.Equal("radarrkey", _http.Calls.Single(c => c.Path.Contains("/r/")).Headers["X-Api-Key"]);
    }

    [Fact]
    public async Task Is_cached_for_seconds_or_until_forgotten()
    {
        await _status.LoadAsync(Ct);
        await _status.LoadAsync(Ct);
        Assert.Equal(2, _http.Calls.Count);

        _status.Forget();
        await _status.LoadAsync(Ct);
        Assert.Equal(4, _http.Calls.Count);

        _time.Now += TimeSpan.FromSeconds(11);
        Assert.True((await _status.LoadAsync(Ct)).Updating); // the last one at once
        await _http.Reaches(6);
        Assert.False((await _status.LoadAsync(Ct)).Updating);

        _settings = _settings with { RadarrKey = "neu" };
        await _status.LoadAsync(Ct);
        Assert.Equal(8, _http.Calls.Count);
    }

    [Fact]
    public async Task One_service_down_keeps_the_other_and_is_asked_again_after_a_minute()
    {
        _http.On(Radarr, "{}", HttpStatusCode.Unauthorized);

        var arr = await _status.LoadAsync(Ct);

        Assert.Equal(2, arr.Series.Count);
        Assert.Contains("Radarr", Assert.Single(arr.Warnings));
        Assert.DoesNotContain("radarrkey", arr.Warnings[0]);
        _time.Now += TimeSpan.FromSeconds(59);
        Assert.Single((await _status.LoadAsync(Ct)).Warnings);
        Assert.Equal(2, _http.Calls.Count);
        _time.Now += TimeSpan.FromSeconds(2);
        await _status.LoadAsync(Ct);
        await _http.Reaches(4);
    }

    [Fact]
    public async Task Short_break_keeps_what_was_known()
    {
        await _status.LoadAsync(Ct);
        _http.On(Sonarr, "{}", HttpStatusCode.BadGateway);
        _status.Forget();

        var arr = await _status.LoadAsync(Ct);

        Assert.Equal(2, arr.Series.Count);
        Assert.Empty(arr.Warnings);
    }

    [Fact]
    public async Task Without_radarr_sonarr_is_cached_as_usual()
    {
        _settings = _settings with { RadarrUrl = string.Empty, RadarrKey = string.Empty };

        await _status.LoadAsync(Ct);
        await _status.LoadAsync(Ct);
        Assert.Single(_http.Calls);
        _time.Now += TimeSpan.FromSeconds(11);
        await _status.LoadAsync(Ct);
        await _http.Reaches(2);
    }

    [Fact]
    public async Task Nothing_set_up_is_a_hint()
    {
        _settings = new(string.Empty, string.Empty, string.Empty, string.Empty);

        var arr = await _status.LoadAsync(Ct);

        Assert.Equal(2, arr.Warnings.Count);
        Assert.Empty(_http.Calls);
    }
}
