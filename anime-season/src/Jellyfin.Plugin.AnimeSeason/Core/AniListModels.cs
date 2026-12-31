namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>A date AniList may only know in part.</summary>
public record FuzzyDate(int? Year, int? Month, int? Day);

public record MediaTitle(string? Romaji, string? English, string? Native);

public record MediaCover(string? ExtraLarge, string? Large, string? Color);

public record Studio(string? Name);

public record StudioList(IReadOnlyList<Studio>? Nodes);

public record RelationNode(int Id, string? Type, string? Format, int? Episodes);

public record RelationEdge(string? RelationType, RelationNode? Node);

public record RelationList(IReadOnlyList<RelationEdge>? Edges);

/// <summary>A direct prequel; Episodes is 0 when unknown.</summary>
public record Prequel(int Id, int Episodes);

/// <summary>One anime on AniList.</summary>
public record Media
{
    /// <summary>
    /// A finale in the first three weeks of a season still belongs to the season before
    /// (e.g. a summer anime ending on October 1).
    /// </summary>
    private const int FinaleGraceDays = 21;

    public int Id { get; init; }

    public int? IdMal { get; init; }

    public string? Format { get; init; }

    public string? Status { get; init; }

    public int? Episodes { get; init; }

    public IReadOnlyList<string>? Genres { get; init; }

    public int? AverageScore { get; init; }

    public string? SiteUrl { get; init; }

    public string? Description { get; init; }

    public MediaTitle? Title { get; init; }

    public IReadOnlyList<string>? Synonyms { get; init; }

    public MediaCover? CoverImage { get; init; }

    public FuzzyDate? StartDate { get; init; }

    public FuzzyDate? EndDate { get; init; }

    public StudioList? Studios { get; init; }

    public RelationList? Relations { get; init; }

    /// <summary>Gets the English title, else the romanised one, else the native one.</summary>
    public string DisplayTitle
        => new[] { Title?.English, Title?.Romaji, Title?.Native }.FirstOrDefault(t => !string.IsNullOrEmpty(t)) ?? $"AniList {Id}";

    public Season? StartSeason() => FirstDay(StartDate) is { } start ? Season.Of(start) : null;

    /// <summary>
    /// The season the anime ended (or is planned to end) in; null while AniList has no end month.
    /// </summary>
    public Season? EndSeason()
    {
        if (FirstDay(EndDate) is not { } end)
        {
            return null;
        }

        var ended = Season.Of(end);
        if (EndDate!.Day is null or 0)
        {
            return ended;
        }

        // Only an anime that started earlier ran over into its end season; one that starts and
        // ends in the same weeks (all episodes at once) stays.
        var shifted = Season.Of(end.AddDays(-FinaleGraceDays));
        return StartSeason() == ended ? ended : shifted;
    }

    public IReadOnlyList<Prequel> Prequels()
        => (Relations?.Edges ?? [])
            .Where(e => e.RelationType == "PREQUEL" && e.Node?.Type == "ANIME")
            .Select(e => new Prequel(e.Node!.Id, e.Node.Episodes ?? 0))
            .ToList();

    private static DateTime? FirstDay(FuzzyDate? date)
        => date is { Year: > 0, Month: > 0 }
            ? new DateTime(date.Year.Value, date.Month.Value, Math.Max(date.Day ?? 1, 1), 0, 0, 0, DateTimeKind.Utc)
            : null;
}
