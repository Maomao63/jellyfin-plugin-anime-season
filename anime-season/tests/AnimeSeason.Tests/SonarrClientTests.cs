using System.Net;
using Jellyfin.Plugin.AnimeSeason.Core;
using Xunit;

namespace AnimeSeason.Tests;

public class SonarrClientTests
{
    private readonly FakeHttp _http = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reads_regular_seasons_only()
    {
        _http.On("GET /base/api/v3/series", """
            [{"id":7,"tvdbId":400,"title":"Series A","seasons":[
              {"seasonNumber":0,"statistics":{"episodeFileCount":2,"totalEpisodeCount":2}},
              {"seasonNumber":1,"statistics":{"episodeFileCount":23,"totalEpisodeCount":24}},
              {"seasonNumber":2}]},
             {"id":8,"title":"without TVDB","seasons":[]}]
            """);

        var series = await new SonarrClient(_http.Client).SeriesAsync("http://sonarr:8989/base/", "k", Ct);

        Assert.Equal([400], series.Keys);
        Assert.Equal([new SonarrSeason(1, 23, 24), new SonarrSeason(2, 0, 0)], series[400].Seasons);
        Assert.Equal("k", _http.Calls[0].Headers["X-Api-Key"]);
    }

    [Theory]
    [InlineData("http://sonarr")]
    [InlineData("http://sonarr/")]
    public async Task Links_to_the_page_of_a_series(string baseUrl)
    {
        _http.On("GET /api/v3/series", """[{"tvdbId":1,"titleSlug":"one-punch-man"},{"tvdbId":2}]""");

        var series = await new SonarrClient(_http.Client).SeriesAsync(baseUrl, "k", Ct);

        Assert.Equal(["http://sonarr/series/one-punch-man", ""], series.Values.Select(s => s.Url));
    }

    [Fact]
    public async Task Links_to_the_page_of_a_film()
    {
        _http.On("GET /api/v3/movie", """[{"tmdbId":77,"title":"Film"}]""");

        Assert.Equal("http://radarr/movie/77", Assert.Single(await new RadarrClient(_http.Client).MoviesAsync("http://radarr/", "k", Ct)).Url);
    }

    [Fact]
    public async Task Knows_whether_new_seasons_are_taken()
    {
        _http.On("GET /api/v3/series", """
            [{"tvdbId":1,"year":2015,"monitored":true,"monitorNewItems":"all"},{"tvdbId":2,"monitored":true,"monitorNewItems":"none"},{"tvdbId":3,"monitored":false,"monitorNewItems":"all"}]
            """);

        var series = await new SonarrClient(_http.Client).SeriesAsync("http://sonarr", "k", Ct);

        Assert.Equal([true, false, false], series.Values.Select(s => s.TakesNewSeasons));
        Assert.Equal((2015, true), (series[1].Year, series[1].Monitored));
    }

    [Fact]
    public async Task Season_with_a_single_monitored_episode_counts_as_monitored()
    {
        // "Pilot" in Sonarr: the season itself is off, but its first episode is waited for
        _http.On("GET /api/v3/series", """
            [{"tvdbId":1,"monitored":true,"seasons":[
                {"seasonNumber":1,"monitored":false,"statistics":{"nextAiring":"2027-01-04T14:00:00Z","totalEpisodeCount":12}},
                {"seasonNumber":2,"monitored":false,"statistics":{"totalEpisodeCount":12}}]},
             {"tvdbId":2,"monitored":false,"seasons":[{"seasonNumber":1,"monitored":false,"statistics":{"nextAiring":"2027-01-04T14:00:00Z"}}]}]
            """);

        var series = await new SonarrClient(_http.Client).SeriesAsync("http://sonarr", "k", Ct);

        Assert.Equal([true, false, false], series.Values.SelectMany(s => s.Seasons).Select(s => s.Monitored));
    }

    [Fact]
    public async Task Error_message_never_contains_the_key()
    {
        _http.On("GET /api/v3/series", "{}", HttpStatusCode.Unauthorized);

        var ex = await Assert.ThrowsAsync<ServiceException>(() => new SonarrClient(_http.Client).SeriesAsync("http://sonarr", "secret-test-value", Ct));

        Assert.Equal(401, ex.Status);
        Assert.DoesNotContain("secret-test-value", ex.ToString());
    }

    [Fact]
    public async Task Bad_address_is_a_readable_error()
        => await Assert.ThrowsAsync<ServiceException>(() => new SonarrClient(_http.Client).SeriesAsync("sonarr without http", "k", Ct));
}
