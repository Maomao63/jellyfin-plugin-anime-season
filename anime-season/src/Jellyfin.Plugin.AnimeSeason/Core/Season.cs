namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>
/// One AniList season: WINTER (Jan-Mar), SPRING (Apr-Jun), SUMMER (Jul-Sep), FALL (Oct-Dec).
/// </summary>
public readonly record struct Season(string Name, int Year)
{
    private static readonly string[] s_order = ["WINTER", "SPRING", "SUMMER", "FALL"];
    private static readonly string[] s_english = ["Winter", "Spring", "Summer", "Fall"];
    private static readonly string[] s_german = ["Winter", "Frühling", "Sommer", "Herbst"];

    /// <summary>Gets the English name, e.g. "Fall 2026".</summary>
    public string Label => $"{s_english[Index]} {Year}";

    /// <summary>Gets the German name, e.g. "Herbst 2026".</summary>
    public string GermanLabel => $"{s_german[Index]} {Year}";

    /// <summary>Gets a sortable id, e.g. "2026-FALL".</summary>
    public string Key => $"{Year}-{Name}";

    private int Index => Math.Max(0, Array.IndexOf(s_order, Name));

    private int Ordinal => (Year * 4) + Index;

    public static Season Of(DateTime date) => new(s_order[(date.Month - 1) / 3], date.Year);

    public Season Next() => FromOrdinal(Ordinal + 1);

    public Season Previous() => FromOrdinal(Ordinal - 1);

    /// <summary>The seasons of the page as it shows them: the last one, the current one and the next.</summary>
    public static IReadOnlyList<(string When, Season Season)> OfPage(DateTime date)
    {
        var current = Of(date);
        return [("last", current.Previous()), ("current", current), ("next", current.Next())];
    }

    public bool IsBefore(Season other) => Ordinal < other.Ordinal;

    private static Season FromOrdinal(int ordinal) => new(s_order[ordinal % 4], ordinal / 4);
}
