namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>
/// Answer of the watchlist. Status is "ok", "nameTaken", "deleted" or "error"; Dismissed are the
/// items the user took out of this source's category.
/// </summary>
public record SyncResult(string Status, int Added, int Removed, IReadOnlyList<Guid> Dismissed, string Message);

/// <summary>Fills a category of the watchlist plugin.</summary>
public interface IWatchlistSync
{
    /// <summary>Gets why the watchlist cannot be used, or null.</summary>
    string? Problem { get; }

    /// <summary>Hands over the complete list of one source.</summary>
    Task<SyncResult> SyncAsync(Guid userId, string source, string name, IReadOnlyList<Guid> itemIds);
}
