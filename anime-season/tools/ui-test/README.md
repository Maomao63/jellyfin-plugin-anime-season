# Test page for the tab

A copy of Jellyfin's home page with invented data, together with the script of the Watchlist plugin.
`web/` holds Jellyfin's own stylesheets and is not part of the repository: fetch them with
`../../../watchlist/tools/ui-test/fetch-jellyfin-css.sh` and copy them here.

    ./shot.sh season "mode=season"        # screenshot in out/, result as JSON
    ./config.sh                           # the settings page

- `mode`: season, queue, queued, reserve, reservedialog, info, dialog, request, monitored, link, special, speciallink, follow, movie, search, finish, filter, both, alone (with `alone=1`), backas, backwl, backhome
- `via=seerr`: a user whose series go through Seerr. `via=&seerr=off`: nothing is set up
- Others: `lang=de`, `modern=1`, `noskin=1`, `order=season`, `user=1`, `warn=1`, `down=1`, `refuse=1`, `theme=…`
