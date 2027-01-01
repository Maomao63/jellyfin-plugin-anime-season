<p align="center">
  <img src="logo.png" alt="Anime Season for Jellyfin" width="560">
</p>

<h3 align="center">The anime season on your Jellyfin home screen: see what you have, request the rest.</h3>

<p align="center">
  <img src="https://img.shields.io/badge/Jellyfin-12.4%2B-AA5CC3?logo=jellyfin&logoColor=00A4DC&labelColor=black" alt="Jellyfin 12.4+">
  <a href="https://github.com/Maomao63/jellyfin-plugin-anime-season/releases"><img src="https://img.shields.io/badge/dynamic/json?url=https%3A%2F%2Fraw.githubusercontent.com%2FMaomao63%2Fjellyfin-plugin-anime-season%2Fmain%2Fmanifest.json&query=%24%5B0%5D.versions%5B0%5D.version&label=Release&prefix=v&labelColor=black&color=00A4DC" alt="Anime Season: latest version"></a>
  <a href="https://github.com/Maomao63/jellyfin-plugin-anime-season/releases"><img src="https://img.shields.io/github/downloads/Maomao63/jellyfin-plugin-anime-season/total?label=Downloads&labelColor=black&color=AA5CC3" alt="Downloads of both plugins"></a>
  <a href="https://github.com/Maomao63/jellyfin-plugin-anime-season/stargazers"><img src="https://img.shields.io/github/stars/Maomao63/jellyfin-plugin-anime-season?style=flat&label=Stars&labelColor=black&color=f2b84b" alt="Stars"></a>
  <a href="../LICENSE"><img src="https://img.shields.io/github/license/Maomao63/jellyfin-plugin-anime-season?label=License&labelColor=black&color=555" alt="License GPL-3.0"></a>
</p>

<p align="center">
  <a href="#-install"><b>Install</b></a> ·
  <a href="#-setup"><b>Setup</b></a> ·
  <a href="#-requests"><b>Requests</b></a> ·
  <a href="#-season-finish"><b>Season-Finish</b></a> ·
  <a href="#-privacy"><b>Privacy</b></a> ·
  <a href="../README.md"><b>All plugins</b></a>
</p>

---

## ✨ Features

- **Season overview:** the last, the current and the next season from AniList, most popular first, with cover, genres, studio, start date and score.
- **Queue:** titles TheTVDB does not list yet can be reserved. The plugin looks every hour and requests them in Sonarr once their series and season are certain. A list above the seasons shows what is waiting.
- **Status at a glance:** in your library (with the number of episodes), or already in Sonarr or Radarr, for example *In Sonarr · 2/8*.
- **Series straight to Sonarr:** with the seasons and episodes of TheTVDB. New anime can be requested even if TMDB does not list them yet.
- **Films through Seerr**, with your users' own accounts, limits and approvals.
- **Careful matching:** a sequel leads to the right season of its series. If a match is not certain, you pick the series yourself, and the plugin remembers it.
- **Filters** by format, title, genre and studio, or only what is missing.
- **Links** to AniList and MyAnimeList, and for administrators to Sonarr and Radarr.
- **Season-Finish (optional):** collects finished anime in a category of the [Watchlist](../watchlist/README.md) plugin.
- **English and German**, following the display language each user has set in Jellyfin.

## ⚡ Install

> [!IMPORTANT]
> Anime Season needs the [File Transformation](https://github.com/IAmParadox27/jellyfin-plugin-file-transformation) plugin.

Follow the [installation steps](../README.md#-install) of this repository and pick **Anime Season** in the catalog. The tab shows up behind *Favorites*.

## 🔧 Setup

Open **Dashboard → Plugins → Anime Season**. The tab works without any of this; you need it to see what is monitored and to request titles.

| Setting | What to enter |
| --- | --- |
| **Sonarr** | Address and API key (*Sonarr → Settings → General*) of the Sonarr that holds your anime series. |
| **Radarr** | The same for films. It is only read. |
| **Request series in Sonarr** | Save the address and key first, then pick the quality profile and root folder for new series. |
| **Who else may request in Sonarr?** | Administrators always can. Tick other users only if they may add series without approval. |
| **Seerr** | Address, API key and the servers for anime series and films. Needed for films, and for series of everyone who may not request in Sonarr. |

Use addresses that Jellyfin's server can reach, for example `http://192.0.2.10:8989`. Keys are stored in a file that only the server's account can read, and are never sent to a browser.

## 📥 Requests

| Title | What happens |
| --- | --- |
| New series | It is added to Sonarr with the picked season monitored, season folders and the series type *Standard*. Sonarr monitors seasons that are listed later by itself (*Monitor New Seasons: All*). |
| Sequel of a series in Sonarr | The new season is switched on and searched, and Sonarr monitors later ones by itself. Its other seasons stay as they are. |
| Sequel TheTVDB does not list yet | If Sonarr has the series, you can request it all the same: Sonarr then monitors new seasons and takes it once it is listed. |
| Series that is switched off in Sonarr | It is switched on with only the picked season. |
| No certain match | You pick the series from Sonarr's search. If Sonarr already monitors it, **Only save the match** links the two without changing Sonarr. |
| Film | It is requested in Seerr with the user's own account. |

- Nothing happens without a click. You see the series and its seasons first, except for titles you put in the queue.
- **Specials** (season 0 on TheTVDB) show their state but are not requested. Switch them on in Sonarr by hand.
- **Requests in Sonarr need no approval and have no limit.** That is why only administrators and the users you choose can make them. Everyone else requests series in Seerr as usual.

**Why not Seerr for everything?** Seerr works with TMDB. New anime often appear there late, without the number Sonarr needs, or with other seasons and episode counts than on TheTVDB. Then a request fails, or only part of a season is downloaded.

## 🏁 Season-Finish

Every six hours, or at once with **Check Finish now**, the plugin puts anime that are ready to watch in one go into a watchlist category, for example "Fall 2026-Finish".

- A series is **finished** when AniList says so, Sonarr has a file for every episode and knows at least as many as AniList, and Jellyfin shows them all. Films count as soon as they are in the library.
- A series goes into the season in which it **ends**. A finale in the first three weeks of a season still counts for the season before.
- Titles you remove stay out, and a category you delete is not created again.
- If AniList, Sonarr or your library cannot be reached, nothing changes.

It needs Sonarr and [Watchlist](../watchlist/README.md) 1.7.0 or newer.

## 🔍 How titles are matched

AniList knows neither TheTVDB nor TMDB numbers, so the plugin uses

1. the community list [Fribb/anime-lists](https://github.com/Fribb/anime-lists), directly or through the season before,
2. the titles (also the original ones), years and start dates in Sonarr and Radarr,
3. Sonarr's search on TheTVDB, in the background for titles the list does not know. They show *Checking …* meanwhile, and the results are kept.

Only an unambiguous match counts: the same title with the same start date or a fitting year.

## 🔒 Privacy

- The server contacts AniList, GitHub (for the matching list) and the Sonarr, Radarr and Seerr you set up. There is no telemetry.
- Your browser loads covers from AniList, and posters from TMDB when you search in Seerr.

## 📄 License

[GPL-3.0](../LICENSE)
