using System.Net;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.AnimeSeason.Adapters;
using Jellyfin.Plugin.AnimeSeason.Core;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.AnimeSeason;

public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        // Own client: no logging of addresses, no redirects that could carry a key elsewhere.
        var http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        })
        {
            Timeout = Timeout.InfiniteTimeSpan, // every call sets its own limit
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("jellyfin-plugin-anime-season/1.0");

        serviceCollection.AddSingleton(_ => new SettingsStore(DataFolder()));
        serviceCollection.AddSingleton(_ => new FinishStateStore(DataFolder()));
        serviceCollection.AddSingleton(_ => new PickStore(DataFolder()));
        serviceCollection.AddSingleton(_ => new QueueStore(DataFolder()));
        serviceCollection.AddSingleton(_ => new AniListClient(http, TimeProvider.System));
        serviceCollection.AddSingleton(_ => new MappingStore(http, TimeProvider.System));
        serviceCollection.AddSingleton(_ => new SonarrClient(http));
        serviceCollection.AddSingleton(_ => new SeerrClient(http));
        serviceCollection.AddSingleton(_ => new RadarrClient(http));
        serviceCollection.AddSingleton(s =>
        {
            var settings = s.GetRequiredService<SettingsStore>();
            return new ArrStatus(
                s.GetRequiredService<SonarrClient>(),
                s.GetRequiredService<RadarrClient>(),
                () => settings.Current.Arr,
                TimeProvider.System);
        });
        serviceCollection.AddSingleton<SeriesMatcher>();
        serviceCollection.AddSingleton(s =>
        {
            var settings = s.GetRequiredService<SettingsStore>();
            return new AutoMatches(DataFolder(), s.GetRequiredService<AniListClient>(), s.GetRequiredService<SeriesMatcher>(), () => settings.Current.Sonarr, TimeProvider.System);
        });
        serviceCollection.AddSingleton<ILibraryIndex, LibraryIndex>();
        serviceCollection.AddSingleton<IWatchlistSync, WatchlistBridge>();
        serviceCollection.AddSingleton(s =>
        {
            var settings = s.GetRequiredService<SettingsStore>();
            return new SeasonPage(
                s.GetRequiredService<AniListClient>(),
                s.GetRequiredService<MappingStore>(),
                s.GetRequiredService<ArrStatus>(),
                s.GetRequiredService<ILibraryIndex>(),
                () => settings.Current.Seerr is not null,
                TimeProvider.System,
                s.GetRequiredService<PickStore>(),
                s.GetRequiredService<AutoMatches>(),
                queue: s.GetRequiredService<QueueStore>());
        });
        serviceCollection.AddSingleton(s =>
        {
            var settings = s.GetRequiredService<SettingsStore>();
            return new RequestService(
                s.GetRequiredService<SeerrClient>(),
                () => settings.Current is { Seerr: { } connection } c ? new RequestSettings(connection, c.SonarrServerId, c.RadarrServerId) : null);
        });
        serviceCollection.AddSingleton(s =>
        {
            var settings = s.GetRequiredService<SettingsStore>();
            return new SonarrRequests(
                s.GetRequiredService<AniListClient>(),
                s.GetRequiredService<MappingStore>(),
                s.GetRequiredService<SonarrClient>(),
                s.GetRequiredService<SeriesMatcher>(),
                s.GetRequiredService<AutoMatches>(),
                s.GetRequiredService<PickStore>(),
                () => settings.Current.Direct,
                TimeProvider.System);
        });
        serviceCollection.AddSingleton(s =>
        {
            var settings = s.GetRequiredService<SettingsStore>();
            var users = s.GetRequiredService<IUserManager>();
            return new SonarrQueue(
                s.GetRequiredService<QueueStore>(),
                s.GetRequiredService<SonarrRequests>(),
                TimeProvider.System,
                id => users.GetUserById(id) is { } user && settings.Current.MayRequestInSonarr(id, user.HasPermission(PermissionKind.IsAdministrator)));
        });
        serviceCollection.AddSingleton(s =>
        {
            var settings = s.GetRequiredService<SettingsStore>();
            var server = s.GetRequiredService<IServerConfigurationManager>();
            return new FinishRunner(
                s.GetRequiredService<AniListClient>(),
                s.GetRequiredService<MappingStore>(),
                s.GetRequiredService<SonarrClient>(),
                s.GetRequiredService<ILibraryIndex>(),
                s.GetRequiredService<IWatchlistSync>(),
                () => settings.Current is { FinishEnabled: true } c ? new FinishSettings(c.SonarrUrl, c.SonarrKey, c.FinishUsers, server.Configuration.UICulture?.StartsWith("de", StringComparison.OrdinalIgnoreCase) == true) : null,
                s.GetRequiredService<FinishStateStore>(),
                TimeProvider.System);
        });
    }

    private static string DataFolder()
        => Plugin.Instance?.DataFolderPath ?? throw new InvalidOperationException("The plugin is not loaded yet.");
}
