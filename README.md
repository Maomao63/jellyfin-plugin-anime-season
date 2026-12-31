# Maomao's Jellyfin plugins

Two plugins for [Jellyfin](https://jellyfin.org) in one repository. Add it once, install what you like, and get updates automatically.

| | Plugin | What it does |
| --- | --- | --- |
| <img src="anime-season/logo.png" alt="" width="180"> | **[Anime Season](anime-season/README.md)** | A tab with the current and the next anime season. It shows what you already have and requests the rest: series in Sonarr, films through Seerr. |
| <img src="watchlist/logo.png" alt="" width="180"> | **[Watchlist](watchlist/README.md)** | A personal watchlist with your own categories, and a bookmark button next to every favorite heart. |

Each one works on its own. Together they can do one thing more: Anime Season puts anime that have finished and are complete into a watchlist category such as "Fall 2026-Finish".

## ⚡ Install

You need **Jellyfin 12.4 or newer** and an administrator account.

1. In Jellyfin open **Dashboard → Plugins → Repositories** and add both repositories
   (skip the second one if you already use File Transformation):

   **Maomao's plugins**
   ```
   https://raw.githubusercontent.com/Maomao63/jellyfin-plugins/main/manifest.json
   ```
   **IAmParadox27** (File Transformation)
   ```
   https://www.iamparadox.dev/jellyfin/plugins/manifest.json
   ```
2. Open the **Catalog** and install **File Transformation**, then **Anime Season**, **Watchlist** or both.
3. **Restart** Jellyfin and reload the web page (<kbd>Ctrl</kbd>+<kbd>F5</kbd>).

[File Transformation](https://github.com/IAmParadox27/jellyfin-plugin-file-transformation) adds the plugins to Jellyfin's web page without changing any of its files.

## 🔄 Updates

Jellyfin looks for new versions by itself with the scheduled task **Update Plugins** and installs them. They become active the next time Jellyfin restarts.

Do you have Watchlist from its former repository `jellyfin-plugin-watchlist`? Add the repository above and remove the old one. Your lists stay.

## 📱 Where they work

In everything that shows Jellyfin's web page: browsers, Jellyfin Media Player and the mobile apps that are built on it. Apps with an interface of their own, such as Swiftfin, Findroid or Android TV, do not load them.

## 🛠️ For developers

Needs the .NET 10 SDK and Python 3.

```bash
dotnet run --project anime-season/tests/AnimeSeason.Tests
dotnet run --project watchlist/tests/Watchlist.Tests
python3 build.py anime-season      # dist/anime-season_<version>.zip
```

To release, raise `<Version>` in the plugin's `.csproj` and the changelog in its `build.json`, then push the tag `<plugin>-v<version>`. The workflow tests, builds, publishes the release and updates `manifest.json`.

## 💬 Feedback

Found a bug or got an idea? Open an [issue](https://github.com/Maomao63/jellyfin-plugins/issues).

## 📄 License

[GPL-3.0](LICENSE). This is an independent project, not affiliated with Jellyfin, AniList, TheTVDB, TMDB, Sonarr, Radarr or Seerr.
