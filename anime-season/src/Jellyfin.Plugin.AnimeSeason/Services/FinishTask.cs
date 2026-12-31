using Jellyfin.Plugin.AnimeSeason.Core;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.AnimeSeason.Services;

/// <summary>Runs the Finish check every six hours.</summary>
public class FinishTask : IScheduledTask
{
    private readonly FinishRunner _runner;
    private readonly SettingsStore _settings;
    private readonly ILogger<FinishTask> _logger;

    public FinishTask(FinishRunner runner, SettingsStore settings, ILogger<FinishTask> logger)
    {
        _runner = runner;
        _settings = settings;
        _logger = logger;
    }

    public string Name => "Anime Season: check Finish";

    public string Key => "Jellyfin.Plugin.AnimeSeason.Finish";

    public string Description => "Adds finished anime of the season to the watchlist.";

    public string Category => "Anime Season";

    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        if (!_settings.Current.FinishEnabled)
        {
            return;
        }

        var summary = await _runner.RunAsync(cancellationToken).ConfigureAwait(false);
        Log(_logger, summary);
        progress.Report(100);
    }

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.IntervalTrigger, IntervalTicks = TimeSpan.FromHours(6).Ticks };
    }

    internal static void Log(ILogger logger, FinishSummary summary)
        => logger.LogInformation(
            "Anime Season: Finish checked {Checked}, added {Added}, removed {Removed}, skipped {Skipped}. {Notes}",
            summary.Checked,
            summary.Added,
            summary.Removed,
            summary.Skipped,
            string.Join("; ", summary.Notes));
}
