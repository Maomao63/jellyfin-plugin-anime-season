using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>
/// Decides whether a series on TheTVDB is an AniList anime. Only certain matches count; in doubt
/// the user picks the series.
/// </summary>
public static partial class TitleMatch
{
    private const int SameStartDays = 2; // time zones and advance screenings

    private const int MaxKept = 200_000; // far above a library and the page together

    // A library has tens of thousands of titles, and each anime is compared with all of them
    private static readonly ConcurrentDictionary<string, string> s_normalized = new();
    private static int s_kept; // counting the dictionary itself locks all of it

    private enum Grade
    {
        None,
        Undated, // same title, the other side has no date yet
        Year, // same title, about the same time
        Date, // one title begins with the other, same start date
        Exact, // same title, same start date
    }

    /// <summary>Whether the series is certainly this anime itself, starting with its first season.</summary>
    public static bool Fits(Media media, SonarrSeries series) => Rate(media, series) > Grade.None;

    /// <summary>The one series that fits best; null when none fits or two fit equally well.</summary>
    public static SonarrSeries? Best(Media media, IEnumerable<SonarrSeries> list)
    {
        SonarrSeries? hit = null;
        var top = Grade.None;
        var tie = false;
        var topDrawn = false;
        foreach (var series in list)
        {
            var grade = Rate(media, series);
            var drawn = IsAnimation(series.Genres);

            // Without a matching start date other genres mean a live-action namesake
            if (grade == Grade.None || (grade < Grade.Date && series.Genres.Count > 0 && !drawn))
            {
                continue;
            }

            // TheTVDB has double entries; the one marked as animation counts
            if (grade > top || (grade == top && drawn && !topDrawn))
            {
                (hit, top, tie, topDrawn) = (series, grade, false, drawn);
            }
            else if (grade == top && drawn == topDrawn)
            {
                tie = true;
            }
        }

        return tie ? null : hit;
    }

    /// <summary>What to search for: the native title first, as it is the most exact one.</summary>
    public static IReadOnlyList<string> Queries(Media media, int max)
        => new[] { media.Title?.Native, media.Title?.English, media.Title?.Romaji }
            .Concat(media.Synonyms ?? [])
            .OfType<string>()
            .Where(t => t.Length <= 200 && Normalized(t).Length > 0)
            .DistinctBy(Normalized)
            .Take(max)
            .ToList();

    /// <summary>The distance of two full dates (yyyy-MM-dd), or null.</summary>
    public static int? DaysApart(FuzzyDate? start, string? date)
        => start is { Year: > 0, Month: > 0, Day: > 0 }
            && DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var other)
            ? Math.Abs(new DateOnly(start.Year.Value, start.Month.Value, start.Day.Value).DayNumber - other.DayNumber)
            : null;

    /// <summary>Letters and digits only, without accents, a trailing year, case or width.</summary>
    internal static string Normalized(string? title)
    {
        if (string.IsNullOrEmpty(title))
        {
            return string.Empty;
        }

        if (s_normalized.TryGetValue(title, out var known))
        {
            return known;
        }

        if (Interlocked.Increment(ref s_kept) > MaxKept)
        {
            s_normalized.Clear();
            Interlocked.Exchange(ref s_kept, 0);
        }

        return s_normalized[title] = Normalize(title);
    }

    private static string Normalize(string title)
    {
        var text = TrailingYear().Replace(title.Normalize(NormalizationForm.FormKC), string.Empty)
            .Replace("&", " and ", StringComparison.Ordinal)
            .ToLowerInvariant();
        var letters = text.Normalize(NormalizationForm.FormD)
            .Where(c => char.IsLetterOrDigit(c) || c is '\u3099' or '\u309A'); // Japanese voicing marks change the letter
        return string.Concat(letters).Normalize(NormalizationForm.FormC);
    }

    private static bool IsAnimation(IReadOnlyList<string> genres)
        => genres.Any(g => g.StartsWith("anim", StringComparison.OrdinalIgnoreCase));

    private static List<string> TitlesOf(Media media)
        => new[] { media.Title?.English, media.Title?.Romaji, media.Title?.Native }.Concat(media.Synonyms ?? []).OfType<string>().ToList();

    private static Grade Rate(Media media, SonarrSeries series)
    {
        var own = TitlesOf(media);
        var other = series.AltTitles.Prepend(series.Title).ToList();
        var (exact, prefix) = Relation(own, other);
        var days = DaysApart(media.StartDate, series.FirstAired);
        if (!prefix)
        {
            // The subtitle is translated differently, the start day is the same
            return days == 0 && IsAnimation(series.Genres) && SameHead(own, other) ? Grade.Date : Grade.None;
        }

        if (days <= SameStartDays)
        {
            return exact ? Grade.Exact : Grade.Date;
        }

        if (!exact)
        {
            return Grade.None;
        }

        var sequel = media.Prequels().Count > 0;
        if (series.Year == 0)
        {
            // A sequel's namesake is an earlier season; only its main titles count, not a synonym
            var main = new[] { media.Title?.English, media.Title?.Romaji, media.Title?.Native }.OfType<string>().ToList();
            return sequel && !Relation(main, other).Exact ? Grade.None : Grade.Undated;
        }

        if (days > 100 || (sequel && days > 14) || media.StartDate?.Year is not > 0)
        {
            return Grade.None;
        }

        var years = Math.Abs(media.StartDate.Year.Value - series.Year);
        return years == 0 || (!sequel && years == 1) ? Grade.Year : Grade.None;
    }

    /// <summary>Whether two titles are equal, or one begins with the other (a subtitle was added or left out).</summary>
    private static (bool Exact, bool Prefix) Relation(List<string> own, List<string> other)
    {
        var prefix = false;
        var others = other.Select(Normalized).Where(t => t.Length > 0).ToList();
        foreach (var a in own.Select(Normalized).Where(t => t.Length > 0))
        {
            foreach (var b in others)
            {
                if (a == b)
                {
                    return (true, true);
                }

                var (shorter, longer) = a.Length < b.Length ? (a, b) : (b, a);
                var need = shorter[0] < 0x80 ? 8 : 5; // Latin letters say less than Japanese ones
                prefix |= shorter.Length >= need && longer.StartsWith(shorter, StringComparison.Ordinal) && !SideStory().IsMatch(longer[shorter.Length..]);
            }
        }

        return (false, prefix);
    }

    /// <summary>Whether two titles share the part before the subtitle.</summary>
    private static bool SameHead(List<string> own, List<string> other)
    {
        static (string Head, string Tail)? Split(string title)
            => title.IndexOf(':', StringComparison.Ordinal) is > 0 and var i ? (Normalized(title[..i]), Normalized(title[(i + 1)..])) : null;

        return own.Select(Split).OfType<(string Head, string Tail)>().Any(a =>
            a.Head.Length >= 8 && !SideStory().IsMatch(a.Tail)
            && other.Select(Split).OfType<(string Head, string Tail)>().Any(b => b.Head == a.Head && !SideStory().IsMatch(b.Tail)));
    }

    [GeneratedRegex(@"\(\s*(19|20)\d\d\s*\)\s*$")]
    private static partial Regex TrailingYear();

    // By-products that start in the same week as their series
    [GeneratedRegex("mini|pilot|omake|special|shorts|recap|ova|ミニ|特別|おまけ")]
    private static partial Regex SideStory();
}
