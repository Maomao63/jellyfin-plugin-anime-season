using System.Runtime.Loader;
using Jellyfin.Plugin.AnimeSeason.Core;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;

namespace Jellyfin.Plugin.AnimeSeason.Services;

/// <summary>
/// Registers the index.html transformation with the File Transformation plugin on server start.
/// </summary>
public class StartupTask : IScheduledTask, IConfigurableScheduledTask
{
    private const string TransformationId = "a3c1d0de-52c7-4b7e-8b52-0f3b6f1f7c21";

    private readonly ILogger<StartupTask> _logger;
    private readonly AniListClient _aniList;
    private readonly MappingStore _mapping;
    private readonly ArrStatus _arr;

    public StartupTask(SettingsStore settings, AniListClient aniList, MappingStore mapping, ArrStatus arr, ILogger<StartupTask> logger)
    {
        _logger = logger;
        _aniList = aniList;
        _mapping = mapping;
        _arr = arr;
        TransformationPatches.Settings = settings;

    }

    public string Name => "Anime Season: add to the web client";

    public string Key => "Jellyfin.Plugin.AnimeSeason.Startup";

    public string Description => "Adds the tab through the File Transformation plugin.";

    public string Category => "Startup Services";

    public bool IsHidden => true;

    public bool IsEnabled => true;

    public bool IsLogged => false;

    /// <summary>Reads ahead what the tab needs, so the first visitor after a restart does not wait.</summary>
    private async Task ReadAheadAsync()
    {
        try
        {
            var others = Task.WhenAll(_mapping.EntriesAsync(CancellationToken.None), _arr.LoadAsync(CancellationToken.None));
            foreach (var (_, season) in Season.OfPage(DateTime.Now))
            {
                await _aniList.SeasonAsync(season, CancellationToken.None).ConfigureAwait(false);
            }

            await others.ConfigureAwait(false);
        }
        catch (ServiceException ex)
        {
            _logger.LogInformation("Anime Season: not read ahead: {Message}", ex.Message);
        }
    }

    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        _ = Task.Run(ReadAheadAsync, CancellationToken.None);
        var assembly = AssemblyLoadContext.All
            .SelectMany(context => context.Assemblies)
            .FirstOrDefault(a => a.FullName?.Contains(".FileTransformation", StringComparison.Ordinal) ?? false);

        var pluginInterface = assembly?.GetType("Jellyfin.Plugin.FileTransformation.PluginInterface");
        var register = pluginInterface?.GetMethod("RegisterTransformation");
        if (register is null)
        {
            _logger.LogWarning("Anime Season: plugin \"File Transformation\" not found. Without it the tab will not appear.");
            return Task.CompletedTask;
        }

        var payload = new JObject
        {
            { "id", TransformationId },
            { "fileNamePattern", "index.html" }, // must match other plugins exactly, otherwise File Transformation skips it
            { "callbackAssembly", typeof(TransformationPatches).Assembly.FullName },
            { "callbackClass", typeof(TransformationPatches).FullName },
            { "callbackMethod", nameof(TransformationPatches.IndexHtml) }
        };

        register.Invoke(null, new object?[] { payload });
        _logger.LogInformation("Anime Season: web UI injected via File Transformation.");
        progress.Report(100);
        return Task.CompletedTask;
    }

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.StartupTrigger };
    }
}
