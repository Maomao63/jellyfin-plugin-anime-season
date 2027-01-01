<p align="center">
  <img src="anime-season/logo.png" alt="Anime Season for Jellyfin" width="560">
</p>

<h3 align="center">The anime season on your Jellyfin home screen: see what you have, request the rest.</h3>

<p align="center">
  <img src="https://img.shields.io/badge/Jellyfin-12.4%2B-AA5CC3?logo=jellyfin&logoColor=00A4DC&labelColor=black" alt="Jellyfin 12.4+">
  <a href="https://github.com/Maomao63/jellyfin-plugin-anime-season/releases"><img src="https://img.shields.io/badge/dynamic/json?url=https%3A%2F%2Fraw.githubusercontent.com%2FMaomao63%2Fjellyfin-plugin-anime-season%2Fmain%2Fmanifest.json&query=%24%5B0%5D.versions%5B0%5D.version&label=Anime%20Season&prefix=v&labelColor=black&color=00A4DC" alt="Anime Season: latest version"></a>
  <a href="https://github.com/Maomao63/jellyfin-plugin-anime-season/releases"><img src="https://img.shields.io/badge/dynamic/json?url=https%3A%2F%2Fraw.githubusercontent.com%2FMaomao63%2Fjellyfin-plugin-anime-season%2Fmain%2Fmanifest.json&query=%24%5B1%5D.versions%5B0%5D.version&label=Watchlist&prefix=v&labelColor=black&color=00A4DC" alt="Watchlist: latest version"></a>
  <a href="https://github.com/Maomao63/jellyfin-plugin-anime-season/releases"><img src="https://img.shields.io/github/downloads/Maomao63/jellyfin-plugin-anime-season/total?label=Downloads&labelColor=black&color=AA5CC3" alt="Downloads of both plugins"></a>
  <a href="https://github.com/Maomao63/jellyfin-plugin-anime-season/stargazers"><img src="https://img.shields.io/github/stars/Maomao63/jellyfin-plugin-anime-season?style=flat&label=Stars&labelColor=black&color=f2b84b" alt="Stars"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/Maomao63/jellyfin-plugin-anime-season?label=License&labelColor=black&color=555" alt="License GPL-3.0"></a>
</p>

---

This repository holds two plugins for [Jellyfin](https://jellyfin.org). Add it once, install one or both, and get updates automatically.

| Plugin | What it does |
| --- | --- |
| **[Anime Season](anime-season/README.md)** | A tab with the last, the current and the next anime season. It shows what you already have and requests the rest: series in Sonarr, films through Seerr. Titles TheTVDB does not list yet wait in a queue. |
| **[Watchlist](watchlist/README.md)** | A personal watchlist with your own categories, and a bookmark button next to every favorite heart. |

Each one works on its own. Together they can do one thing more: Anime Season puts anime that have finished and are complete into a watchlist category such as "Fall 2026-Finish".

<p align="center">
  <a href="anime-season/README.md"><img src="anime-season/assets/season.png" alt="The Anime Season tab on the home screen" width="900"></a>
  <br><sub>Anime Season on the home screen. All titles and covers are made up.</sub>
</p>

## ⚡ Install

You need **Jellyfin 12.4 or newer** and an administrator account.

1. In Jellyfin open **Dashboard → Plugins → Repositories** and add both repositories
   (skip the second one if you already use File Transformation):

   **Anime Season and Watchlist**
   ```
   https://raw.githubusercontent.com/Maomao63/jellyfin-plugin-anime-season/main/manifest.json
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

Watchlist is also available on its own from [jellyfin-plugin-watchlist](https://github.com/Maomao63/jellyfin-plugin-watchlist), always in the same versions. If you add this repository, remove that one. Your lists stay.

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

Found a bug or got an idea? Open an [issue](https://github.com/Maomao63/jellyfin-plugin-anime-season/issues).

## 📄 License

[GPL-3.0](LICENSE). This is an independent project, not affiliated with Jellyfin, AniList, TheTVDB, TMDB, Sonarr, Radarr or Seerr.
