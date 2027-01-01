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
  <a href="#-features"><b>Features</b></a> ·
  <a href="#-install"><b>Install</b></a> ·
  <a href="#-setup"><b>Setup</b></a> ·
  <a href="#-requests"><b>Requests</b></a> ·
  <a href="#-the-queue"><b>Queue</b></a> ·
  <a href="#-season-finish"><b>Season-Finish</b></a> ·
  <a href="#-faq"><b>FAQ</b></a> ·
  <a href="../README.md"><b>All plugins</b></a>
</p>

<p align="center">
  <img src="assets/season.png" alt="The Anime Season tab: cards with cover, score, and whether each anime is in Jellyfin or Sonarr" width="900">
  <br><sub>All titles and covers in these pictures are made up.</sub>
</p>

## What is it for?

Every three months dozens of new anime start. This plugin adds a tab to Jellyfin's home screen that answers three questions for each of them:

- **Do I have it?** Your Jellyfin library, Sonarr and Radarr are checked for you.
- **How far is it?** Each card shows the episodes, for example *In Sonarr · 3/12 ep.*
- **Can I get it?** One click requests it, with the right season already selected.

## ✨ Features

| | |
| --- | --- |
| 📅 **Three seasons** | The last, the current and the next season from AniList, most popular first. |
| 👀 **Status at a glance** | In your library, monitored in Sonarr or Radarr, or not listed yet. The tab keeps itself up to date. |
| 📥 **Series straight to Sonarr** | With the seasons and episodes of TheTVDB, even if TMDB does not list a new anime yet. |
| 🎬 **Films through Seerr** | With your users' own accounts, limits and approvals. |
| ⏳ **Queue** | Reserve anime that TheTVDB does not list yet. They are [requested by themselves](#-the-queue) once they are. |
| 🎯 **Careful matching** | Sequels lead to the right season of their series. If a match is not certain, you decide, and the plugin remembers it. |
| 🏁 **Season-Finish** | Optional: collects anime that are [finished and complete](#-season-finish) in your [Watchlist](../watchlist/README.md). |
| 🔎 **Filters and links** | Format, title, genre, studio or only what is missing. Links to AniList and MyAnimeList, and for administrators to Sonarr and Radarr. |
| 🌍 **Two languages** | English and German, following the display language each user has set in Jellyfin. |

## ⚡ Install

> [!IMPORTANT]
> Anime Season needs **Jellyfin 12.4 or newer** and the [File Transformation](https://github.com/IAmParadox27/jellyfin-plugin-file-transformation) plugin.

Follow the [installation steps](../README.md#-install) of this repository and pick **Anime Season** in the catalog. After a restart the tab shows up behind *Favorites*.

## 🔧 Setup

Open **Dashboard → Plugins → Anime Season**. The tab works without any of this; you need it to see what is monitored and to request titles.

| Setting | What to enter |
| --- | --- |
| **Sonarr** | Address and API key (*Sonarr → Settings → General*) of the Sonarr that holds your anime series. |
| **Radarr** | The same for films. It is only read. |
| **Request series in Sonarr** | Save the address and key first, then pick the quality profile and root folder for new series. |
| **Who else may request in Sonarr?** | Administrators always can. Tick other users only if they may add series without approval. |
| **Seerr** | Address, API key and the servers for anime series and films. Needed for films, and for series of everyone who may not request in Sonarr. |

Use addresses that Jellyfin's server can reach, for example `http://192.0.2.10:8989`.

## 📥 Requests

| Title | What the plugin does |
| --- | --- |
| New series | Adds it to Sonarr with the seasons you ticked. |
| New season of a series in Sonarr | Switches the season on and leaves the others as they are. |
| Season TheTVDB does not list yet | If Sonarr has the series, Sonarr takes the season by itself once it is listed. Otherwise you can use the [queue](#-the-queue). |
| No certain match | Lets you pick the series yourself and remembers it. **Only save the match** links a title without changing Sonarr. |
| Special (season 0) | Shows its state, but does not request it. Switch it on in Sonarr by hand. |
| Film | Requests it in Seerr with the user's own account. |

Every request in Sonarr also sets *Monitor New Seasons* to *All*, so Sonarr monitors later seasons by itself.

> [!NOTE]
> Requests in Sonarr need no approval and have no limit. That is why only administrators and the users you choose can make them. Everyone else requests series in Seerr as usual.

## ⏳ The queue

<p align="center">
  <img src="assets/queue.png" alt="The queue: two titles waiting for TheTVDB" width="900">
</p>

Some anime are announced long before TheTVDB lists them. Click **Reserve** and the plugin takes care of the rest:

1. The title waits in the queue, and its card says *In the queue*.
2. Every hour the plugin looks whether TheTVDB lists it.
3. Once the series **and** the season are certain, it is requested in Sonarr.

If TheTVDB lists the series but the season is not clear, nothing is requested. The list then says **Needs you**, and you pick the season. You can take your titles out at any time; administrators can take out all of them.

The queue is for series only, and for users who may request in Sonarr.

## 🏁 Season-Finish

For everyone who likes to watch a season in one go: the plugin puts anime that are completely there into a watchlist category such as **Fall 2026-Finish**. It checks every six hours, or at once with **Check Finish now**.

- A series is **finished** when AniList says so, Sonarr has a file for every episode and knows at least as many as AniList, and Jellyfin shows them all. Films count as soon as they are in the library.
- A series belongs to the season in which it **ends**. A finale in the first three weeks of a season still counts for the season before.
- Titles you remove stay out, and a category you delete is not created again.
- If AniList, Sonarr or your library cannot be reached, nothing changes.

It needs Sonarr and [Watchlist](../watchlist/README.md) 1.7.0 or newer.

## ❓ FAQ

<details>
<summary><b>Why not Seerr for everything?</b></summary>
<br>

Seerr works with TMDB. New anime often appear there late, without the number Sonarr needs, or with other seasons and episode counts than on TheTVDB. Then a request fails, or only part of a season is downloaded.
</details>

<details>
<summary><b>A title says "Not listed". What does that mean?</b></summary>
<br>

AniList knows the anime, but TheTVDB does not list it yet. Click **Reserve** to put it in the queue.
</details>

<details>
<summary><b>How does the plugin know which series a title is?</b></summary>
<br>

AniList knows neither TheTVDB nor TMDB numbers, so the plugin uses

1. the community list [Fribb/anime-lists](https://github.com/Fribb/anime-lists), directly or through the season before,
2. the titles (also the original ones), years and start dates in Sonarr and Radarr,
3. Sonarr's search on TheTVDB, in the background. These titles show *Checking …* meanwhile, and the results are kept.

Only an unambiguous match counts: the same title with the same start date or a fitting year.
</details>

<details>
<summary><b>I do not see the tab, or it looks old after an update.</b></summary>
<br>

Restart Jellyfin after installing or updating, then reload the web page with <kbd>Ctrl</kbd>+<kbd>F5</kbd>. Check that File Transformation is installed. The tab works [wherever Jellyfin's web page is shown](../README.md#-where-they-work).
</details>

## 🔒 Privacy

- The server contacts AniList, GitHub (for the matching list) and the Sonarr, Radarr and Seerr you set up. **There is no telemetry.**
- Your browser loads covers from AniList, and posters from TMDB when you search in Seerr.
- API keys are stored in a file that only the server's account can read, and are never sent to a browser.
- The plugin never deletes anything in Sonarr or Radarr.

## 💬 Feedback

Found a bug or got an idea? Open an [issue](https://github.com/Maomao63/jellyfin-plugin-anime-season/issues).

Using Silo? There is a [sister plugin](https://github.com/Maomao63/silo-plugin-anime-season-manager) for it.

## 📄 License

[GPL-3.0](../LICENSE). This is an independent project, not affiliated with Jellyfin, AniList, TheTVDB, TMDB, Sonarr, Radarr or Seerr.
