#!/usr/bin/env bash
# Usage: ./config.sh [language]. Checks the settings page with an invented server: first setup, suggestion, saving, failure.
D=$(cd "$(dirname "$0")" && pwd)
BROWSER=${BROWSER:-$(command -v chromium || command -v brave || command -v google-chrome-stable)}
mkdir -p "$D/web" "$D/out"
{ cat <<'H'
<!doctype html><html lang="LANGUAGE"><meta charset="utf-8"><link rel="stylesheet" href="main.jellyfin.d0fe7ebed50c35511f89.css"><link rel="stylesheet" href="themes/dark/theme.css">
<script>
var S = { seerrUrl: '', seerrKeySet: false, sonarrUrl: '', sonarrKeySet: false, radarrUrl: '', radarrKeySet: false, seriesThroughSonarr: true, sonarrProfileId: null, sonarrRootFolder: '', sonarrSearch: true, sonarrUsers: [], tabEnabled: true, finishEnabled: false, finishUsers: [] }, POSTS = [], FAIL = false;
window.ApiClient = { accessToken: function () { return 't'; }, getCurrentUserId: function () { return 'aa11'; }, getUrl: function (p) { return 'mock://' + p; } };
window.fetch = function (url, o) {
  var j = function (x, s) { return Promise.resolve(new Response(JSON.stringify(x), { status: s || 200 })); };
  if (/Users$/.test(url)) return j([{ Id: 'aa11', Name: 'Admin', Policy: { IsAdministrator: true } }, { Id: 'bb22', Name: 'Guest <b>', Policy: {} }]);
  if (/Options$/.test(url)) return j({ profiles: [{ id: 1, name: 'HD' }, { id: 20, name: 'Anime HD' }], folders: ['/media/anime'] });
  if (/Targets$/.test(url)) return j({ sonarr: [{ id: 0, name: 'Sonarr' }, { id: 1, name: 'Sonarr Anime' }], radarr: [{ id: 0, name: 'Radarr' }] });
  if (o.method === 'POST') { if (FAIL) return j({ message: 'Season-Finish needs the address and API key of Sonarr.' }, 422); var b = JSON.parse(o.body); POSTS.push(b);
    S = { seerrUrl: b.seerrUrl, seerrKeySet: S.seerrKeySet || !!b.seerrKey, sonarrUrl: b.sonarrUrl, sonarrKeySet: S.sonarrKeySet || !!b.sonarrKey, radarrUrl: b.radarrUrl, radarrKeySet: S.radarrKeySet || !!b.radarrKey, seriesThroughSonarr: b.seriesThroughSonarr, sonarrProfileId: b.sonarrProfileId, sonarrRootFolder: b.sonarrRootFolder, sonarrSearch: b.sonarrSearch, sonarrUsers: b.sonarrUsers, tabEnabled: b.tabEnabled, finishEnabled: b.finishEnabled, finishUsers: b.finishUsers };
    S.sonarrServerId = b.sonarrServerId; S.radarrServerId = b.radarrServerId; }
  return j(JSON.parse(JSON.stringify(S)));
};
</script>
H
echo "<script>"; cat "$D/../../src/Jellyfin.Plugin.AnimeSeason/Web/texts.js"; echo "</script>"
cat "$D/../../src/Jellyfin.Plugin.AnimeSeason/Web/config.html"
cat <<'H'
<script>
var q = function (i) { return document.getElementById(i); }, wait = function () { return new Promise(function (r) { setTimeout(r, 100); }); }, R = {};
var submit = function () { q('asConfigForm').requestSubmit(); return wait(); };
q('AnimeSeasonConfigPage').dispatchEvent(new Event('pageshow'));
wait().then(function () { R.hint = q('asTargetState').textContent; q('asSeerrUrl').value = 'http://s:1'; q('asSeerrKey').value = 'k1'; q('asSonarrUrl').value = 'http://a:2'; q('asSonarrKey').value = 'k2'; return submit(); })
.then(function () { R.keyCleared = q('asSeerrKey').value === ''; R.suggested = [q('asSonarrTarget').value, q('asRadarrTarget').value, q('asProfile').value, q('asFolder').value]; R.users = [q('asUsers').children.length, q('asDirectUsers').textContent]; return submit(); })
.then(function () { FAIL = true; q('asSonarrUrl').value = 'http://stays'; return submit(); })
.then(function () { R.failure = q('asConfigMessage').textContent; R.kept = q('asSonarrUrl').value; R.posts = POSTS; document.title = 'RESULT ' + JSON.stringify(R); });
</script>
H
} | sed "s/LANGUAGE/${1:-en}/" > "$D/web/config.html"
"$BROWSER" --headless=new --disable-gpu --hide-scrollbars --window-size=900,2300 --virtual-time-budget=4000 --screenshot="$D/out/config.png" "file://$D/web/config.html" >/dev/null 2>&1
"$BROWSER" --headless=new --disable-gpu --virtual-time-budget=4000 --dump-dom "file://$D/web/config.html" 2>/dev/null | grep -o '<title>RESULT[^<]*' | sed 's/&quot;/"/g; s/<title>//'
