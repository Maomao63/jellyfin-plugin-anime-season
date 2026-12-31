using Jellyfin.Plugin.AnimeSeason.Core;
using Xunit;

namespace AnimeSeason.Tests;

public class FinishRulesTests
{
    public record Case(string Name, Media Media, Media[] Others, MapEntry[] Entries, SonarrSeason[]? Sonarr, bool Complete, string Reason, int Expected)
    {
        public override string ToString() => Name;
    }

    private static readonly Media S1 = TestData.Media(1);
    private static readonly Media S2 = TestData.Media(2, prequels: 1);
    private static readonly Media Film = TestData.Media(3, "MOVIE", episodes: 1);
    private static readonly Media S2AfterFilm = TestData.Media(4, prequels: 3);

    private static MapEntry Map(int id, int season) => TestData.Tvdb(id, 400, season);

    private static SonarrSeason Season(int number, int have, int total) => new(number, have, total);

    public static TheoryData<Case> Cases => new()
    {
        new Case("simple season", S1, [], [Map(1, 1)], [Season(1, 12, 12)], true, "complete", 12),
        new Case("episode count grew", S1, [], [Map(1, 1)], [Season(1, 12, 13)], false, "12 of 13 episodes", 12),
        new Case("Sonarr knows too few", TestData.Media(1, episodes: 13), [], [Map(1, 1)], [Season(1, 12, 12)], false, "Sonarr knows 12 of 13 episodes", 13),
        new Case("zusammengelegt", S2, [S1], [Map(1, 1), Map(2, 1)], [Season(1, 24, 24)], true, "complete", 24),
        new Case("merged, season 2 missing in Sonarr", S2, [S1], [Map(1, 1), Map(2, 2)], [Season(1, 24, 24)], true, "complete", 24),
        new Case("merged, one missing", S2, [S1], [Map(1, 1), Map(2, 1)], [Season(1, 23, 24)], false, "23 of 24 episodes", 24),
        new Case("prequel without episode count", S2, [TestData.Media(1, episodes: 0)], [Map(1, 1), Map(2, 1)], [Season(1, 24, 24)], false, "episode count unknown", 0),
        new Case("still airing", TestData.Media(1, status: "RELEASING", episodes: 0), [], [Map(1, 1)], [Season(1, 6, 6)], false, "still airing", 0),
        new Case("not in Sonarr", S1, [], [Map(1, 1)], null, false, FinishRules.NotInSonarr, 0),
        new Case("keine Zuordnung", S1, [], [], [], false, FinishRules.NotMapped, 0),
        new Case("Season 2 getrennt", S2, [S1], [Map(1, 1), Map(2, 2)], [Season(1, 12, 12), Season(2, 12, 12)], true, "complete", 12),
        new Case("Season 2 nur über Vorgänger", S2, [S1], [Map(1, 1)], [Season(1, 12, 12), Season(2, 12, 12)], true, "complete", 12),
        new Case("Film in der Kette", S2AfterFilm, [Film], [Map(4, 1)], [Season(1, 12, 12)], true, "complete", 12),
        new Case("several seasons, none fits", S2, [S1], [Map(2, 3)], [Season(1, 12, 12), Season(2, 12, 12)], false, "season unclear", 0),
        new Case("special of the series", TestData.Media(1, "ONA", episodes: 4), [], [Map(1, 0) with { Special = true }], [Season(1, 12, 12)], false, "one of the specials", 0),
        new Case("Fortsetzung eines Specials", S2, [S1], [Map(1, 0) with { Special = true }], [Season(1, 12, 12)], false, FinishRules.NotMapped, 0),
        new Case("special in the chain does not count", S2, [TestData.Media(1, "ONA", episodes: 4)], [Map(1, 0) with { Special = true }, Map(2, 2)], [Season(1, 12, 12)], true, "complete", 12),
        new Case("Season unbekannt", S1, [], [Map(1, 0)], [Season(1, 12, 12)], true, "complete", 12),
        new Case("Sonarr-Staffel ohne  episodes", TestData.Media(1, episodes: 0), [], [Map(1, 1)], [Season(1, 0, 0)], false, "episode count unknown", 0),
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Evaluate(Case c)
    {
        var all = c.Others.Append(c.Media).ToDictionary(m => m.Id);
        var series = new Dictionary<int, SonarrSeries>();
        if (c.Sonarr is not null)
        {
            series[400] = new SonarrSeries(400, "Series", c.Sonarr);
        }

        var verdict = FinishRules.Evaluate(c.Media, all, c.Entries.ToDictionary(e => e.AniListId), series);

        Assert.Equal((c.Complete, c.Reason, c.Expected), (verdict.Complete, verdict.Reason, verdict.Expected));
    }

    [Fact]
    public void Verdict_names_the_sonarr_season()
    {
        var verdict = FinishRules.Evaluate(
            S2,
            new Dictionary<int, Media> { [1] = S1, [2] = S2 },
            new Dictionary<int, MapEntry> { [1] = Map(1, 1), [2] = Map(2, 2) },
            new Dictionary<int, SonarrSeries> { [400] = new(400, "Series", [Season(1, 24, 24)]) });

        Assert.Equal((400, 1, 24, 24), (verdict.TvdbId, verdict.Season, verdict.Have, verdict.Total));
    }

    [Fact]
    public void Prequel_loop_ends()
    {
        var a = TestData.Media(1, prequels: 2);
        var b = TestData.Media(2, prequels: 1);

        var verdict = FinishRules.Evaluate(
            a,
            new Dictionary<int, Media> { [1] = a, [2] = b },
            new Dictionary<int, MapEntry> { [1] = Map(1, 1), [2] = Map(2, 1) },
            new Dictionary<int, SonarrSeries> { [400] = new(400, "Series", [Season(1, 24, 24)]) });

        Assert.True(verdict.Complete);
    }
}
