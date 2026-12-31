<p align="center">
  <img src="logo.png" alt="Watchlist for Jellyfin" width="560">
</p>

<h3 align="center">Your personal watchlist for Jellyfin – with categories, right on the home screen.</h3>

<p align="center">
  Bookmark movies and shows with one click · Sort them into your own categories · Everyone gets their own list
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Jellyfin-12.4%2B-AA5CC3?logo=jellyfin&logoColor=00A4DC&labelColor=black" alt="Jellyfin 12.4+">
  <a href="https://github.com/Maomao63/jellyfin-plugin-anime-season/releases"><img src="https://img.shields.io/badge/dynamic/json?url=https%3A%2F%2Fraw.githubusercontent.com%2FMaomao63%2Fjellyfin-plugin-anime-season%2Fmain%2Fmanifest.json&query=%24%5B1%5D.versions%5B0%5D.version&label=Release&prefix=v&labelColor=black&color=00A4DC" alt="Watchlist: latest version"></a>
  <a href="https://github.com/Maomao63/jellyfin-plugin-anime-season/releases"><img src="https://img.shields.io/github/downloads/Maomao63/jellyfin-plugin-anime-season/total?label=Downloads&labelColor=black&color=AA5CC3" alt="Downloads of both plugins"></a>
  <a href="https://github.com/Maomao63/jellyfin-plugin-anime-season/stargazers"><img src="https://img.shields.io/github/stars/Maomao63/jellyfin-plugin-anime-season?style=flat&label=Stars&labelColor=black&color=f2b84b" alt="Stars"></a>
  <a href="../LICENSE"><img src="https://img.shields.io/github/license/Maomao63/jellyfin-plugin-anime-season?label=License&labelColor=black&color=555" alt="License GPL-3.0"></a>
</p>

<p align="center">
  <a href="#-install"><b>Install</b></a> ·
  <a href="#-features"><b>Features</b></a> ·
  <a href="#-compatibility"><b>Compatibility</b></a> ·
  <a href="#-languages"><b>Languages</b></a> ·
  <a href="#-faq"><b>FAQ</b></a> ·
  <a href="../README.md"><b>All plugins</b></a>
</p>

---

## ⚡ Install

> [!IMPORTANT]
> Watchlist needs the [File Transformation](https://github.com/IAmParadox27/jellyfin-plugin-file-transformation) plugin.
> It loads the watchlist into the web UI without changing any Jellyfin files.

Follow the [installation steps](../README.md#-install) of this repository and pick **Watchlist** in the catalog.
**Watchlist** then shows up right after *Favorites*. No configuration needed.

## ✨ Features

### 🔖 Bookmark from anywhere
- A **bookmark button** sits right next to every favorite heart – on details pages, in season and episode lists and on cards
- One click opens a small dialog: tick one or more categories, or create a new one on the spot
- Works for **movies, series, seasons and episodes**

### 🗂️ Your own categories
- Create, rename, reorder and delete categories
- The built-in **Watch later** category is always there and splits itself into collapsible **Movies**, **Series** and **Anime** groups
- **Watch later** hides series you have finished and brings them back with the next new episode; your own categories always show everything
- Filter by category, hide watched items, sort by date added or title

### 🏠 Feels like part of Jellyfin
- **Watchlist** link right after *Favorites* – in the top bar (*Modern* layout), in the side menu, or as a home tab (*Legacy* layouts)
- Follows the colors of your theme
- **Speaks your language:** follows the display language each user has set in Jellyfin ([19 languages](#-languages), English as fallback)
- **Every user has their own list**

## 🧩 Compatibility

| | |
| --- | --- |
| **Jellyfin** | 12.4 or newer |
| **Layouts** | *Modern* (top bar link) and *Legacy* desktop/mobile (home tab) · direct link: `#/home?tab=2` |
| **Built-in themes** | Dark, Light, Apple TV, Blue Radiance, Purple Haze, WMC |
| **CSS themes** | Tested with [ElegantFin](https://github.com/lscambo13/ElegantFin) (tab gets a matching icon). Others should work if they keep Jellyfin's standard classes |
| **Clients** | Everything that uses the Jellyfin web UI: browser, Jellyfin Media Player, … |
| **TV layout** | Should work, not tested on TV devices or with a remote yet |

## 🌍 Languages

Watchlist switches automatically to the display language each user has chosen in Jellyfin
(*User settings → Display → Display language*). If a language is not available yet, it falls back to English.

English · Deutsch · Français · Español · Italiano · Nederlands · Português · Polski · Svenska · Dansk · Norsk ·
Čeština · Русский · Українська · Türkçe · 日本語 · 한국어 · 简体中文 · 繁體中文

Spotted a clumsy translation or missing your language? Open an [issue](https://github.com/Maomao63/jellyfin-plugin-anime-season/issues) –
all texts live in one place at the top of
[`watchlist.js`](src/Jellyfin.Plugin.Watchlist/Web/watchlist.js).

## ❓ FAQ

<details>
<summary><b>Why don't I see it in the Jellyfin app on my phone / TV?</b></summary>

The watchlist is part of the **web UI**. Native apps with their own interface (e.g. Swiftfin, Findroid, Android TV)
don't load it. Open Jellyfin in a browser or use Jellyfin Media Player instead.
</details>

<details>
<summary><b>How does the Anime group work?</b></summary>

Everything from a library whose name contains **"anime"** (for example *Anime* or *Anime Movies*) goes into the Anime
group of *Watch later*. Everything else is sorted into Movies or Series automatically.
</details>

<details>
<summary><b>Where is my data stored? Is it kept on updates?</b></summary>

One JSON file per user in `<jellyfin data>/watchlist/<user id>.json` (in Docker usually `/config/data/watchlist/`).
Updating the plugin keeps your data.
</details>

<details>
<summary><b>The Watchlist link doesn't show up</b></summary>

- Make sure **File Transformation** is installed and enabled
- Restart Jellyfin after installing
- Reload the page without cache: <kbd>Ctrl</kbd>+<kbd>F5</kbd> (macOS: <kbd>Shift</kbd>+<kbd>Cmd</kbd>+<kbd>R</kbd>)
</details>

## 🛠️ For developers

<details>
<summary><b>Building</b></summary>

Requires the .NET 10 SDK.

```bash
python3 ../build.py watchlist          # -> ../dist/watchlist_<version>.zip
dotnet run --project tests/Watchlist.Tests
```
</details>

<details>
<summary><b>API</b></summary>

These endpoints require a signed-in user and only touch that user's list.

| Method | Path | Body |
| --- | --- | --- |
| GET | `/Watchlist` | – |
| GET | `/Watchlist/Anime` | – |
| POST | `/Watchlist/Categories` | `{ "name": "..." }` |
| POST | `/Watchlist/Categories/{id}/Rename` | `{ "name": "..." }` |
| DELETE | `/Watchlist/Categories/{id}` | – |
| POST | `/Watchlist/Categories/Order` | `{ "ids": ["...", "..."] }` |
| POST | `/Watchlist/Items/{itemId}` | `{ "categoryIds": ["..."] }` (empty = remove) |

Administrators and API keys can do the same for any user, for example to keep a list in sync with another server:

| Method | Path | Body |
| --- | --- | --- |
| GET | `/Watchlist/Users/{userId}` | – |
| POST | `/Watchlist/Users/{userId}/Categories` | `{ "name": "..." }` |
| POST | `/Watchlist/Users/{userId}/Categories/{id}/Rename` | `{ "name": "..." }` |
| DELETE | `/Watchlist/Users/{userId}/Categories/{id}` | – |
| POST | `/Watchlist/Users/{userId}/Categories/{id}/Items` | `{ "add": ["..."], "remove": ["..."] }` (one unknown item in `add` = 404, nothing is changed) |
</details>

<details>
<summary><b>Filling a category from another plugin</b></summary>

A plugin on the same server can keep one category per source in step with a list of items. Look up the type
`Jellyfin.Plugin.Watchlist.PluginInterface` in the loaded assemblies and call
`static Task<string> SyncCategory(string json)`. It never throws.

```jsonc
// in: always send the complete list
{ "userId": "...", "source": "my-plugin:some-key", "name": "Category name", "itemIds": ["...", "..."] }
// out: status is "ok", "nameTaken", "deleted" or "error"
{ "status": "ok", "added": 2, "removed": 0, "dismissed": [], "message": "" }
```

- The category is created on the first call and found by `source` afterwards, so users may rename it.
- Only items added through the same source are ever removed.
- Items (`dismissed`) and categories (`deleted`) the user removed do not come back.
- An existing category of the user with the same name is left alone (`nameTaken`).
</details>

## 💬 Feedback

Found a bug or got an idea? Open an [issue](https://github.com/Maomao63/jellyfin-plugin-anime-season/issues).

## 📄 License

[GPL-3.0](../LICENSE)
