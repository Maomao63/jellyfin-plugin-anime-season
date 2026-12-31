using Jellyfin.Plugin.AnimeSeason.Core;

namespace AnimeSeason.Tests;

public static class TestData
{
    public static Media Media(int id, string format = "TV", string status = "FINISHED", int episodes = 12, params int[] prequels)
        => new()
        {
            Id = id,
            Format = format,
            Status = status,
            Episodes = episodes,
            Title = new MediaTitle("Anime " + id, null, null),
            Relations = new RelationList(prequels.Select(p => new RelationEdge("PREQUEL", new RelationNode(p, "ANIME", "TV", 12))).ToList()),
        };

    public static MapEntry Tvdb(int id, int tvdb, int season) => new(id, 0, [], 0, tvdb, season);

    /// <summary>A series with (season, files) pairs.</summary>
    public static LibrarySeries Series(int tvdb, int tmdb, params (int Number, int Files)[] seasons)
        => new(Guid.NewGuid(), tvdb, tmdb, seasons
            .Select(s => new LibrarySeason(Guid.NewGuid(), s.Number, Enumerable.Range(1, s.Files).Select(n => new EpisodeFile(n, null)).ToList()))
            .ToList());
}
