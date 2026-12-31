using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.AnimeSeason;

/// <summary>
/// Jellyfin sends this class to the dashboard as is, so it stays empty.
/// The real settings (with keys) live in <see cref="Core.SettingsStore"/>.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
}

public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    public static Plugin? Instance { get; private set; }

    public override string Name => "Anime Season";

    public override Guid Id => Guid.Parse("6b0c2f7e-3f0f-4d53-9a55-1c7f4e2b8d10");

    public override string Description => "The anime season on your home screen.";

    public IEnumerable<PluginPageInfo> GetPages()
    {
        yield return new PluginPageInfo { Name = Name, EmbeddedResourcePath = GetType().Namespace + ".Web.config.html" };
    }
}
