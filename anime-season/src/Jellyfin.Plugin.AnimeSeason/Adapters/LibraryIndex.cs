using System.Globalization;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.AnimeSeason.Core;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using TvSeason = MediaBrowser.Controller.Entities.TV.Season;

namespace Jellyfin.Plugin.AnimeSeason.Adapters;

/// <summary>Reads titles from Jellyfin's library with the permissions of one user.</summary>
public class LibraryIndex : ILibraryIndex
{
    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;

    public LibraryIndex(ILibraryManager libraryManager, IUserManager userManager)
    {
        _libraryManager = libraryManager;
        _userManager = userManager;
    }

    public LibrarySnapshot Load(Guid userId, IReadOnlySet<int> tvdbIds, IReadOnlySet<int> tmdbTvIds, IReadOnlySet<int> tmdbMovieIds)
    {
        var user = _userManager.GetUserById(userId) ?? throw new ServiceException("A Jellyfin user in the settings no longer exists.");

        var movies = Find(user, BaseItemKind.Movie, new HashSet<int>(), tmdbMovieIds)
            .Select(m => new LibraryMovie(m.Id, ProviderId(m, MetadataProvider.Tmdb)))
            .ToList();

        var series = Find(user, BaseItemKind.Series, tvdbIds, tmdbTvIds);
        if (series.Count == 0)
        {
            return new LibrarySnapshot([], movies);
        }

        var ids = series.Select(s => s.Id).ToArray();
        var seasons = Query(user, BaseItemKind.Season, q => q.AncestorIds = ids).OfType<TvSeason>().ToLookup(s => s.SeriesId);
        var episodes = Query(user, BaseItemKind.Episode, q =>
        {
            q.AncestorIds = ids;
            q.IsVirtualItem = false; // only real files
        }).OfType<Episode>().ToLookup(e => e.SeriesId);

        return new LibrarySnapshot(series.Select(s => ToSeries(s, seasons[s.Id], episodes[s.Id])).ToList(), movies);
    }

    private static LibrarySeries ToSeries(BaseItem series, IEnumerable<TvSeason> seasons, IEnumerable<Episode> episodes)
    {
        var files = episodes
            .Where(e => e is { ParentIndexNumber: >= 0, IndexNumber: > 0 })
            .ToLookup(e => e.ParentIndexNumber!.Value, e => new EpisodeFile(e.IndexNumber!.Value, e.IndexNumberEnd));
        var regular = seasons
            .Where(s => s.IndexNumber > 0 && files.Contains(s.IndexNumber.Value))
            .GroupBy(s => s.IndexNumber!.Value)
            .Select(g => new LibrarySeason(g.First().Id, g.Key, files[g.Key].ToList()))
            .OrderBy(s => s.Number)
            .ToList();
        return new LibrarySeries(series.Id, ProviderId(series, MetadataProvider.Tvdb), ProviderId(series, MetadataProvider.Tmdb), regular) { Specials = files[0].ToList() };
    }

    private static int ProviderId(BaseItem item, MetadataProvider provider)
        => int.TryParse(item.GetProviderId(provider), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;

    private static string[] Texts(IReadOnlySet<int> ids) => ids.Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray();

    private IReadOnlyList<BaseItem> Find(User user, BaseItemKind kind, IReadOnlySet<int> tvdbIds, IReadOnlySet<int> tmdbIds)
    {
        var providers = new Dictionary<string, string[]>();
        if (tvdbIds.Count > 0)
        {
            providers[nameof(MetadataProvider.Tvdb)] = Texts(tvdbIds);
        }

        if (tmdbIds.Count > 0)
        {
            providers[nameof(MetadataProvider.Tmdb)] = Texts(tmdbIds);
        }

        // Without any id the filter would be ignored and match the whole library.
        return providers.Count == 0 ? [] : Query(user, kind, q =>
        {
            q.HasAnyProviderIds = providers;
            q.IsVirtualItem = false;
        });
    }

    private IReadOnlyList<BaseItem> Query(User user, BaseItemKind kind, Action<InternalItemsQuery> filter)
    {
        var query = new InternalItemsQuery(user)
        {
            IncludeItemTypes = [kind],
            Recursive = true,
            GroupByPresentationUniqueKey = false, // keep copies in several libraries apart
        };
        filter(query);
        return _libraryManager.GetItemList(query);
    }
}
