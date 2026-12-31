namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>
/// Whether an anime is complete in Sonarr. Season, Have and Total describe the Sonarr season,
/// Expected is what AniList counts for the parts in it.
/// </summary>
public record Verdict(bool Complete, string Reason, int TvdbId = 0, int Season = 0, int Have = 0, int Total = 0, int Expected = 0);

/// <summary>Ported from the Silo plugin (finish.go), including its test cases.</summary>
public static class FinishRules
{
    public const string NotMapped = "not on TheTVDB";
    public const string NotInSonarr = "not in Sonarr";

    private const string IsSpecial = "one of the specials";

    /// <summary>Whether this format forms a series' chain of seasons.</summary>
    public static bool IsSeries(Media media) => media.Format is "TV" or "TV_SHORT" or "ONA";

    /// <summary>
    /// Complete means: finished on AniList, and the Sonarr season has a file for every episode
    /// and at least as many episodes as AniList counts.
    /// </summary>
    public static Verdict Evaluate(
        Media media,
        IReadOnlyDictionary<int, Media> all,
        IReadOnlyDictionary<int, MapEntry> entries,
        IReadOnlyDictionary<int, SonarrSeries> series)
    {
        if (Targets.Tvdb(media, entries) is not var (tvdbId, number))
        {
            return new Verdict(false, NotMapped);
        }

        if (!series.TryGetValue(tvdbId, out var show))
        {
            return new Verdict(false, NotInSonarr, tvdbId);
        }

        if (entries.TryGetValue(media.Id, out var own) && own.Special)
        {
            return new Verdict(false, IsSpecial, tvdbId);
        }

        if (media.Status != "FINISHED")
        {
            return new Verdict(false, "still airing", tvdbId);
        }

        var parts = Chain(media, all, entries, tvdbId);
        var season = number > 0 ? show.Seasons.FirstOrDefault(s => s.Number == number) : null;
        if (season is not null)
        {
            // Only the parts mapped to this very season count.
            parts = parts
                .Where(p => p.Id == media.Id
                    || (entries.TryGetValue(p.Id, out var e) && e.TvdbId == tvdbId && e.TvdbSeason == number))
                .ToList();
        }
        else if (show.Seasons.Count == 1)
        {
            // Sonarr keeps the whole anime in one season: count the whole chain
            season = show.Seasons[0];
            parts = parts.Where(p => !(entries.TryGetValue(p.Id, out var e) && e.Special)).ToList();
        }
        else
        {
            return new Verdict(false, "season unclear", tvdbId);
        }

        var verdict = new Verdict(false, "episode count unknown", tvdbId, season.Number, season.FileCount, season.TotalCount);
        if (parts.Any(p => p.Episodes is null or <= 0))
        {
            return verdict;
        }

        verdict = verdict with { Expected = parts.Sum(p => p.Episodes!.Value) };
        if (verdict.Total < verdict.Expected)
        {
            return verdict with { Reason = $"Sonarr knows {verdict.Total} of {verdict.Expected} episodes" };
        }

        return verdict.Have < verdict.Total
            ? verdict with { Reason = $"{verdict.Have} of {verdict.Total} episodes" }
            : verdict with { Complete = true, Reason = "complete" };
    }

    /// <summary>
    /// Episodes of the earlier parts of an anime in the same season, or in the whole series when
    /// season is 0. Null when a part or its episode count is unknown.
    /// </summary>
    public static int? EarlierEpisodes(
        Media media,
        IReadOnlyDictionary<int, Media> all,
        IReadOnlyDictionary<int, MapEntry> entries,
        int tvdbId,
        int season)
    {
        bool Shares(int id)
            => season == 0
                ? !entries.TryGetValue(id, out var any) || any.TvdbId == 0 || (any.TvdbId == tvdbId && !any.Special)
                : entries.TryGetValue(id, out var e) && e.TvdbId == tvdbId && e.TvdbSeason == season;

        var chain = Chain(media, all, entries, tvdbId);
        if (chain[^1].Prequels().Any(p => !all.ContainsKey(p.Id) && Shares(p.Id)))
        {
            return null;
        }

        var parts = chain.Skip(1).Where(p => Shares(p.Id)).ToList();
        return parts.Any(p => p.Episodes is null or <= 0) ? null : parts.Sum(p => p.Episodes!.Value);
    }

    /// <summary>
    /// The anime and its prequels in the same TVDB series. Stops at films and specials, at
    /// prequels of another series, at unknown ones, and at loops.
    /// </summary>
    private static List<Media> Chain(Media media, IReadOnlyDictionary<int, Media> all, IReadOnlyDictionary<int, MapEntry> entries, int tvdbId)
    {
        var chain = new List<Media> { media };
        for (var current = media; current is not null;)
        {
            current = current.Prequels()
                .Select(p => all.GetValueOrDefault(p.Id))
                .FirstOrDefault(p => p is not null
                    && IsSeries(p)
                    && chain.All(c => c.Id != p.Id)
                    && !(entries.TryGetValue(p.Id, out var e) && e.TvdbId > 0 && e.TvdbId != tvdbId));
            if (current is not null)
            {
                chain.Add(current);
            }
        }

        return chain;
    }
}
