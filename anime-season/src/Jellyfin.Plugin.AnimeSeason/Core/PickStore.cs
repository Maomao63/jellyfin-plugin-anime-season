using System.Text.Json;

namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>The TheTVDB series and season somebody picked for an anime; Season 0 when it stayed open.</summary>
public record Pick(int TvdbId, int Season);

/// <summary>
/// Remembers picks by AniList id, for all users. They count more than the mapping list, so the
/// page shows the state of titles that cannot be matched automatically.
/// </summary>
public class PickStore
{
    private readonly string _path;
    private readonly Lock _lock = new();
    private volatile IReadOnlyDictionary<int, Pick> _picks;

    public PickStore(string folder)
    {
        _path = Path.Combine(folder, "picks.json");
        _picks = Load();
    }

    public void Set(int aniListId, Pick pick)
    {
        lock (_lock)
        {
            var picks = new Dictionary<int, Pick>(_picks) { [aniListId] = pick };
            PrivateFile.Write(_path, picks);
            _picks = picks;
        }
    }

    public void Remove(int aniListId)
    {
        lock (_lock)
        {
            var picks = new Dictionary<int, Pick>(_picks);
            if (picks.Remove(aniListId))
            {
                PrivateFile.Write(_path, picks);
                _picks = picks;
            }
        }
    }

    /// <summary>The mapping list with the picks on top.</summary>
    public IReadOnlyDictionary<int, MapEntry> Apply(IReadOnlyDictionary<int, MapEntry> entries)
    {
        var picks = _picks;
        if (picks.Count == 0)
        {
            return entries;
        }

        var all = new Dictionary<int, MapEntry>(entries);
        foreach (var (id, pick) in picks)
        {
            var old = entries.GetValueOrDefault(id) ?? new MapEntry(id, 0, [], 0, 0, 0);
            if (old.Special && old.TvdbId == pick.TvdbId)
            {
                continue; // picked before the list knew it; none of the seasons is right
            }

            all[id] = old with { TvdbId = pick.TvdbId, TvdbSeason = pick.Season, Special = false, SpecialOf = old.Special ? old.TvdbId : 0 };
        }

        return all;
    }

    private Dictionary<int, Pick> Load()
    {
        try
        {
            return File.Exists(_path) ? JsonSerializer.Deserialize<Dictionary<int, Pick>>(File.ReadAllText(_path)) ?? [] : [];
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return []; // only convenience: the picks can be made again
        }
    }
}
