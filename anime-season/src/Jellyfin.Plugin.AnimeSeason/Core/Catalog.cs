using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>One anime on the page. State is one of the <see cref="CardState"/> values.</summary>
public record Card(
    int AniListId,
    int MalId,
    string Title,
    string TitleRomaji,
    string TitleNative,
    string Cover,
    string Color,
    IReadOnlyList<string> Genres,
    string Format,
    string Status,
    int Episodes,
    int Score,
    string Start,
    int Year,
    string Studio,
    string SiteUrl,
    string Description,
    Target? Target,
    string State,
    int Have,
    int Total,
    ArrLink? ArrLink = null)
{
    /// <summary>Gets a value indicating whether the title is requested in Sonarr, not in Seerr.</summary>
    public bool Direct { get; init; }

    /// <summary>Gets a value indicating whether its place in Sonarr is still being found out.</summary>
    public bool Checking { get; init; }

    /// <summary>Gets a value indicating whether the series is known, but TheTVDB does not list this season yet.</summary>
    public bool Unlisted { get; init; }

    /// <summary>Gets the title's state in the queue, one of the <see cref="QueueState"/> values, or null.</summary>
    public string? Queue { get; init; }

    /// <summary>Gets a value indicating whether it is one of the specials of its series, which are not requested.</summary>
    public bool Special { get; init; }

    /// <summary>Gets a value indicating whether Jellyfin has its series, though maybe not this season.</summary>
    public bool InLibrary { get; init; }

    /// <summary>Gets the episodes of its season that Sonarr has a file for.</summary>
    public int ArrHave { get; init; }

    /// <summary>Gets all episodes of its season that Sonarr knows, or AniList's count when TheTVDB still lists fewer; 0 when the season is unknown.</summary>
    public int ArrTotal { get; init; }
}

/// <summary>The page of an anime in Sonarr or Radarr.</summary>
public record ArrLink(string Service, string Url);

public static class CardState
{
    public const string Present = "present";
    public const string Requested = "requested";
    public const string Missing = "missing";
    public const string Unmapped = "unmapped";
}

/// <summary>One season section of the page. When is "last", "current" or "next".</summary>
public record SeasonView(string Key, string Label, IReadOnlyList<Card> Items, string When = "");

/// <summary>Builds the cards of the season page.</summary>
public static partial class Catalog
{
    /// <summary>
    /// The list learns of new titles late. Those it does not know yet are looked up in Radarr and
    /// Sonarr by title and year, so they still show what is there.
    /// </summary>
    public static IReadOnlyDictionary<int, MapEntry> WithTitles(IEnumerable<Media> media, IReadOnlyDictionary<int, MapEntry> entries, ArrSnapshot arr)
    {
        var films = arr.Films
            .SelectMany(f => f.Titles.Select(t => (Title: Normalized(t), Film: f)))
            .Where(t => t.Title.Length > 0)
            .ToLookup(t => t.Title, t => t.Film);
        ILookup<string, SonarrSeries> Shows(bool alternatives) => arr.Series.Values
            .SelectMany(s => new[] { s.Title, s.Title.Split(": ")[0] }.Concat(alternatives ? s.AltTitles : []).Distinct().Select(t => (Title: Normalized(t), Show: s)))
            .Where(t => t.Title.Length > 0)
            .ToLookup(t => t.Title, t => t.Show);
        var shows = Shows(false); // for sequels: alternative titles also name single seasons
        var allShows = Shows(true);
        var found = new Dictionary<int, MapEntry>();
        foreach (var m in media)
        {
            var old = entries.GetValueOrDefault(m.Id) ?? new MapEntry(m.Id, 0, [], 0, 0, 0);
            if (m.Format == "MOVIE" && Targets.Tmdb(m, entries) is null && Only(films, m, f => f.Year) is { } film)
            {
                found[m.Id] = old with { TmdbMovies = [film.TmdbId] };
            }
            else if (FinishRules.IsSeries(m) && !old.Special && !(Targets.Tvdb(m, entries) is var (id, _) && arr.Series.ContainsKey(id)) && Only(m.Prequels().Count > 0 ? shows : allShows, m, s => s.Year) is { } show)
            {
                // Same title and year as the whole series, so this is its first season
                found[m.Id] = old with { TvdbId = show.TvdbId, TvdbSeason = Math.Max(1, old.TvdbSeason) };
            }
        }

        if (found.Count == 0)
        {
            return entries;
        }

        var all = new Dictionary<int, MapEntry>(entries);
        foreach (var (id, entry) in found)
        {
            all[id] = entry;
        }

        return all;
    }

    /// <summary>The ids to look up in Jellyfin for these anime.</summary>
    public static (HashSet<int> Tvdb, HashSet<int> TmdbTv, HashSet<int> TmdbMovies) LookupIds(IEnumerable<Media> media, IReadOnlyDictionary<int, MapEntry> entries)
    {
        var tvdb = new HashSet<int>();
        var tv = new HashSet<int>();
        var movies = new HashSet<int>();
        foreach (var m in media)
        {
            if (Targets.Tvdb(m, entries) is var (id, _))
            {
                tvdb.Add(id);
            }

            if (Targets.Tmdb(m, entries) is { MediaType: Targets.Tv } target)
            {
                tv.Add(target.TmdbId);
            }

            movies.UnionWith(MovieIds(m, entries));
        }

        return (tvdb, tv, movies);
    }

    /// <summary>The anime whose earlier parts matter, because their series is in Jellyfin.</summary>
    public static IReadOnlyList<Media> InLibrary(IEnumerable<Media> media, IReadOnlyDictionary<int, MapEntry> entries, LibrarySnapshot library)
        => media.Where(m => FindSeries(m, entries, library).Series is not null).ToList();

    /// <param name="season">The season to show.</param>
    /// <param name="media">Its anime.</param>
    /// <param name="entries">The mapping list.</param>
    /// <param name="known">All loaded anime including prequels, by AniList id.</param>
    /// <param name="library">What the user has in Jellyfin.</param>
    /// <param name="arr">What Sonarr and Radarr hold.</param>
    /// <param name="direct">Whether the user requests series in Sonarr.</param>
    /// <param name="checking">Anime that are still being matched.</param>
    public static SeasonView Build(
        Season season,
        IReadOnlyList<Media> media,
        IReadOnlyDictionary<int, MapEntry> entries,
        IReadOnlyDictionary<int, Media> known,
        LibrarySnapshot library,
        ArrSnapshot arr,
        bool direct = false,
        IReadOnlySet<int>? checking = null)
        => new(season.Key, season.Label, media.Select(m => BuildCard(m, entries, known, library, arr, direct, checking?.Contains(m.Id) == true)).ToList());

    /// <summary>
    /// AniList descriptions contain line breaks, tags and entities even when asked for plain text.
    /// </summary>
    internal static string PlainText(string? html)
    {
        var text = BreakTag().Replace(html ?? string.Empty, "\n");
        text = WebUtility.HtmlDecode(AnyTag().Replace(text, string.Empty)).Replace("\r", string.Empty, StringComparison.Ordinal);
        return BlankLines().Replace(text, "\n\n").Trim();
    }

    /// <summary>The TMDB ids of a film; empty for everything else.</summary>
    internal static int[] MovieIds(Media media, IReadOnlyDictionary<int, MapEntry> entries)
        => Targets.Tmdb(media, entries) is { MediaType: Targets.Movie } ? entries[media.Id].TmdbMovies : [];

    private static Card BuildCard(
        Media media,
        IReadOnlyDictionary<int, MapEntry> entries,
        IReadOnlyDictionary<int, Media> known,
        LibrarySnapshot library,
        ArrSnapshot arr,
        bool direct,
        bool checking)
    {
        // Films stay with Seerr, also those the list files under another format
        var target = Targets.Tmdb(media, entries);
        direct = direct && media.Format != "MOVIE" && target?.MediaType != Targets.Movie;
        var total = media.Episodes ?? 0;
        var special = media.Format != "MOVIE" && entries.GetValueOrDefault(media.Id) is { Special: true };
        var found = special ? arr.Specials.GetValueOrDefault(media.Id) : null;
        var have = library.FindMovie(MovieIds(media, entries)) is not null ? 1 : special ? Specials.InLibrary(media, entries[media.Id], found, library)
            : EpisodesInLibrary(media, entries, known, library);
        if (total > 0)
        {
            have = Math.Min(have, total);
        }

        var state = have > 0 ? CardState.Present
            : IsRequested(media, entries, arr, direct) ? CardState.Requested
            : (direct ? Targets.Tvdb(media, entries) is null : target is null) ? CardState.Unmapped
            : CardState.Missing;

        var season = SeasonOf(media, entries, arr);
        var title = media.DisplayTitle;
        var romaji = media.Title?.Romaji ?? string.Empty;
        return new Card(
            media.Id,
            media.IdMal ?? 0,
            title,
            romaji == title ? string.Empty : romaji,
            media.Title?.Native ?? string.Empty,
            media.CoverImage?.ExtraLarge ?? media.CoverImage?.Large ?? string.Empty,
            media.CoverImage?.Color ?? string.Empty,
            media.Genres ?? [],
            media.Format ?? string.Empty,
            media.Status ?? string.Empty,
            total,
            media.AverageScore ?? 0,
            StartText(media.StartDate),
            media.StartDate?.Year ?? 0,
            media.Studios?.Nodes?.FirstOrDefault()?.Name ?? string.Empty,
            media.SiteUrl ?? string.Empty,
            PlainText(media.Description),
            target,
            state,
            have,
            total,
            LinkOf(media, entries, arr))
        {
            Direct = direct,
            Checking = checking && (state is CardState.Missing or CardState.Unmapped),
            Special = direct && special && state == CardState.Missing,
            Unlisted = direct && !special && state == CardState.Missing && IsUnlisted(media, entries, arr),
            InLibrary = media.Format != "MOVIE" && FindSeries(media, entries, library).Series is not null,
            ArrHave = found?.Files ?? season?.FileCount ?? 0,
            ArrTotal = found?.Total ?? ArrTotalOf(media, entries, season, state),
        };
    }

    /// <summary>
    /// Whether Sonarr or Radarr already looks for this anime, or has files Jellyfin does not show
    /// yet. When Sonarr has the very season, only that one counts. Strict: a season with only some
    /// episodes monitored still needs a request, or its later episodes would be missed.
    /// </summary>
    private static bool IsRequested(Media media, IReadOnlyDictionary<int, MapEntry> entries, ArrSnapshot arr, bool strict)
    {
        if (media.Format == "MOVIE")
        {
            var ids = MovieIds(media, entries);
            return arr.Films.Any(f => ids.Contains(f.TmdbId) && (f.Monitored || f.HasFile));
        }

        if (entries.GetValueOrDefault(media.Id) is { Special: true })
        {
            return arr.Specials.GetValueOrDefault(media.Id) is { } found && (found.Wanted || (found.Files > 0 && found.Missing == 0 && found.Files >= found.Total));
        }

        if (SonarrSeriesOf(media, entries) is not var (tvdbId, number)
            || !arr.Series.TryGetValue(tvdbId, out var show))
        {
            return false;
        }

        if (number > 0 && show.Seasons.FirstOrDefault(s => s.Number == number) is { } season)
        {
            return strict
                ? season.Whole || (season.TotalCount > 0 && season.FileCount >= season.TotalCount)
                : season.Monitored || season.FileCount > 0;
        }

        // A new part Sonarr has no season for: it either adds the season by itself later, or keeps
        // the part in the last season ("Season 3 Part 2") and still waits for its episodes.
        return FinishRules.IsSeries(media)
            && show.Monitored
            && (show.TakesNewSeasons || show.Seasons.MaxBy(s => s.Number) is { Monitored: true } last && last.FileCount < last.TotalCount);
    }

    /// <summary>A sequel of a series Sonarr has, whose own season it does not have.</summary>
    private static bool IsUnlisted(Media media, IReadOnlyDictionary<int, MapEntry> entries, ArrSnapshot arr)
        => SonarrSeriesOf(media, entries) is var (tvdbId, number)
            && arr.Series.TryGetValue(tvdbId, out var show)
            && (number > 0 ? show.Season(number) is null : media.Prequels().Count > 0);

    /// <summary>The anime's season in Sonarr, or null.</summary>
    private static SonarrSeason? SeasonOf(Media media, IReadOnlyDictionary<int, MapEntry> entries, ArrSnapshot arr)
        => media.Format != "MOVIE" && SonarrSeriesOf(media, entries) is var (tvdbId, number) && number > 0
            ? arr.Series.GetValueOrDefault(tvdbId)?.Season(number)
            : null;

    /// <summary>Before a season is over, TheTVDB often lists only its first episodes, or none.</summary>
    private static int ArrTotalOf(Media media, IReadOnlyDictionary<int, MapEntry> entries, SonarrSeason? season, string state)
    {
        var listed = season?.TotalCount ?? 0;
        return state == CardState.Requested && media.Status != "FINISHED" && SonarrSeriesOf(media, entries) is { Season: > 0 }
            ? Math.Max(listed, media.Episodes ?? 0)
            : listed;
    }

    /// <summary>Where Sonarr or Radarr shows this anime; null when it is not there.</summary>
    private static ArrLink? LinkOf(Media media, IReadOnlyDictionary<int, MapEntry> entries, ArrSnapshot arr)
    {
        if (media.Format == "MOVIE")
        {
            var ids = MovieIds(media, entries);
            return arr.Films.FirstOrDefault(f => ids.Contains(f.TmdbId)) is { Url.Length: > 0 } film ? new ArrLink("Radarr", film.Url) : null;
        }

        return SonarrSeriesOf(media, entries) is var (tvdbId, _) && arr.Series.GetValueOrDefault(tvdbId) is { Url.Length: > 0 } show
            ? new ArrLink("Sonarr", show.Url)
            : null;
    }

    /// <summary>
    /// Like <see cref="Targets.Tvdb"/>, but a sequel of a special counts to the series as well: the
    /// season is unknown then, which is enough to see whether Sonarr takes new ones.
    /// </summary>
    private static (int TvdbId, int Season)? SonarrSeriesOf(Media media, IReadOnlyDictionary<int, MapEntry> entries)
        => Targets.Tvdb(media, entries)
            ?? (FinishRules.IsSeries(media)
                ? media.Prequels()
                    .Select(p => entries.GetValueOrDefault(p.Id))
                    .Where(e => e is { TvdbId: > 0 })
                    .Select(e => ((int, int)?)(e!.TvdbId, 0))
                    .FirstOrDefault()
                : null);

    /// <summary>The only title that matches one of the anime's names and its year.</summary>
    private static T? Only<T>(ILookup<string, T> titles, Media media, Func<T, int> year)
        where T : class
    {
        // A sequel's synonyms may be those of its series
        var names = new[] { media.Title?.English, media.Title?.Romaji, media.Title?.Native }
            .Concat(media.Prequels().Count == 0 ? media.Synonyms ?? [] : []);
        var hits = names
            .SelectMany(t => titles[Normalized(t)])
            .Where(x => media.StartDate?.Year is { } start && (Math.Abs(year(x) - start) <= 1 || (year(x) == 0 && (media.Format == "MOVIE" || media.Prequels().Count == 0)))) // 0: not dated yet
            .Distinct()
            .ToList();
        return hits.Count == 1 ? hits[0] : null;
    }

    private static string Normalized(string? title)
        => string.Concat((title ?? string.Empty).Normalize(NormalizationForm.FormKC).Where(char.IsLetterOrDigit)).ToUpperInvariant();

    /// <summary>Jellyfin numbers seasons like Sonarr, so TVDB's season goes first.</summary>
    private static (LibrarySeries? Series, int TvdbId, int Season) FindSeries(Media media, IReadOnlyDictionary<int, MapEntry> entries, LibrarySnapshot library)
    {
        var tvdb = Targets.Tvdb(media, entries);
        var tmdb = Targets.Tmdb(media, entries) is { MediaType: Targets.Tv } target ? target : null;
        var season = tvdb is { Season: > 0 } ? tvdb.Value.Season : tmdb?.Season ?? 0;
        return (library.FindSeries(tvdb?.TvdbId ?? 0, tmdb?.TmdbId ?? 0, season), tvdb?.TvdbId ?? 0, season);
    }

    /// <summary>
    /// Episodes of exactly this anime. Several parts may share one season in Jellyfin; the earlier
    /// ones are subtracted. When that is not possible the answer is 0 rather than a guess.
    /// </summary>
    private static int EpisodesInLibrary(Media media, IReadOnlyDictionary<int, MapEntry> entries, IReadOnlyDictionary<int, Media> known, LibrarySnapshot library)
    {
        // Films and specials belong to a series without being one of its seasons.
        if (media.Format == "MOVIE" || (entries.TryGetValue(media.Id, out var own) && own.Special))
        {
            return 0;
        }

        var (series, tvdbId, number) = FindSeries(media, entries, library);
        if (series is null || (number == 0 && !FinishRules.IsSeries(media)))
        {
            return 0;
        }

        if (number > 0 && series.Season(number) is { } season)
        {
            return FinishRules.EarlierEpisodes(media, known, entries, tvdbId, number) is { } before ? Math.Max(0, season.Have - before) : 0;
        }

        if (series.Seasons.Count != 1)
        {
            return 0;
        }

        // Jellyfin may keep the whole anime in one season although the list says "season 2".
        var earlier = FinishRules.EarlierEpisodes(media, known, entries, tvdbId, 0);
        return earlier is null || (earlier == 0 && number > 0) ? 0 : Math.Max(0, series.Seasons[0].Have - earlier.Value);
    }

    private static string StartText(FuzzyDate? date)
    {
        if (date is not { Year: > 0, Month: > 0 })
        {
            return string.Empty;
        }

        var text = string.Create(CultureInfo.InvariantCulture, $"{date.Year:0000}-{date.Month:00}");
        return date.Day > 0 ? text + string.Create(CultureInfo.InvariantCulture, $"-{date.Day:00}") : text;
    }

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BreakTag();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex AnyTag();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex BlankLines();
}
