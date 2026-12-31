using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Jellyfin.Plugin.AnimeSeason.Core;

namespace Jellyfin.Plugin.AnimeSeason.Adapters;

/// <summary>
/// Calls the watchlist plugin in the same server. Plugins cannot share types, so the method is
/// looked up by name and everything travels as JSON.
/// </summary>
public class WatchlistBridge : IWatchlistSync
{
    private const string AssemblyName = "Jellyfin.Plugin.Watchlist";

    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    public string? Problem => FindMethod() is null ? "The Watchlist plugin is missing or older than 1.7.0." : null;

    public async Task<SyncResult> SyncAsync(Guid userId, string source, string name, IReadOnlyList<Guid> itemIds)
    {
        var json = JsonSerializer.Serialize(new { userId, source, name, itemIds }, s_json);
        if (FindMethod()?.Invoke(null, [json]) is not Task<string> call)
        {
            throw new ServiceException(Problem ?? "The Watchlist plugin does not answer.");
        }

        var answer = JsonSerializer.Deserialize<SyncResult>(await call.ConfigureAwait(false), s_json);
        return answer ?? throw new ServiceException("The Watchlist plugin sent an empty answer.");
    }

    private static MethodInfo? FindMethod()
        => AssemblyLoadContext.All
            .SelectMany(context => context.Assemblies)
            .Where(a => a.GetName().Name == AssemblyName)
            .Select(a => a.GetType(AssemblyName + ".PluginInterface")?.GetMethod("SyncCategory", [typeof(string)]))
            .FirstOrDefault(m => m is not null);
}
