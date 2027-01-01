using Jellyfin.Plugin.AnimeSeason.Core;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.AnimeSeason.Services;

/// <summary>Looks every hour whether TheTVDB lists the titles in the queue by now.</summary>
public class QueueTask : IScheduledTask
{
    private readonly SonarrQueue _queue;
    private readonly SettingsStore _settings;
    private readonly ArrStatus _arr;
    private readonly ILogger<QueueTask> _logger;

    public QueueTask(SonarrQueue queue, SettingsStore settings, ArrStatus arr, ILogger<QueueTask> logger)
    {
        _queue = queue;
        _settings = settings;
        _arr = arr;
        _logger = logger;
    }

    public string Name => "Anime Season: check the queue";

    public string Key => "Jellyfin.Plugin.AnimeSeason.Queue";

    public string Description => "Requests titles in Sonarr that were waiting for TheTVDB to list them.";

    public string Category => "Anime Season";

    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        if (_settings.Current.Direct is null || _queue.Current.Entries.Count == 0)
        {
            return;
        }

        var requested = await _queue.CheckAsync(0, cancellationToken).ConfigureAwait(false);
        if (requested is { Count: > 0 })
        {
            _arr.Forget();
            _logger.LogInformation("Anime Season: queue: in Sonarr now: {Titles}", string.Join("; ", requested));
        }

        progress.Report(100);
    }

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.IntervalTrigger, IntervalTicks = TimeSpan.FromHours(1).Ticks };
    }
}
