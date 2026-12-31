using System.Text.Json;

namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>
/// A title the Finish check has handled for a user. Dismissed: the user took it out, it stays out.
/// Listed: it is in the category right now.
/// </summary>
public record FinishEntry(string SeasonName, int SeasonYear, Guid ItemId, bool Dismissed, bool Listed)
{
    public Season Season => new(SeasonName, SeasonYear);
}

/// <summary>Handled titles per user, by AniList id.</summary>
public class FinishState : Dictionary<Guid, Dictionary<int, FinishEntry>>
{
}

public class FinishStateStore
{
    private readonly string _path;

    public FinishStateStore(string folder)
    {
        _path = Path.Combine(folder, "finish.json");
    }

    /// <summary>
    /// An unreadable file is an error, not a fresh start: that would forget what users took out.
    /// </summary>
    public FinishState Load()
    {
        if (!File.Exists(_path))
        {
            return new FinishState();
        }

        try
        {
            return JsonSerializer.Deserialize<FinishState>(File.ReadAllText(_path)) ?? new FinishState();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new ServiceException("The plugin's file finish.json cannot be read.", null, ex);
        }
    }

    public void Save(FinishState state) => PrivateFile.Write(_path, state);
}
