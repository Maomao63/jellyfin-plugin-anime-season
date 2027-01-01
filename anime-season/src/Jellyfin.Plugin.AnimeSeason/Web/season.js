/* Anime Season for Jellyfin: a tab on the home page with the anime of the season. */
(function () {
    'use strict';

    if (window.__animeSeason) return;
    window.__animeSeason = true;

    // From texts.js, which is delivered in front of this file
    var t = window.AnimeSeasonTexts.t;
    var tr = window.AnimeSeasonTexts.tr;
    var lang = window.AnimeSeasonTexts.lang;

    var TAB = '3'; // #/home?tab=3; the watchlist plugin uses 2
    var SESSION_KEY = 'anime-season-tab-active';
    var WATCHLIST_SESSION_KEY = 'watchlist-tab-active';
    var MAX_AGE = 10 * 1000;
    var REFRESH = 15 * 1000;
    var SLOW = 7000;
    var ICON = 'M17 12h-5v5h5v-5zM16 1v2H8V1H6v2H5c-1.11 0-1.99.9-1.99 2L3 19c0 1.1.89 2 2 2h14c1.1 0 2-.9 2-2V5c0-1.1-.9-2-2-2h-1V1h-2zm3 18H5V8h14v11z';
    var TMDB_IMAGE = 'https://image.tmdb.org/t/p/w92';

    var FORMATS = [
        { key: 'all', label: 'All', test: function () { return true; } },
        { key: 'tv', label: 'TV', test: function (f) { return f === 'TV'; } },
        { key: 'ona', label: 'ONA', test: function (f) { return f === 'ONA' || f === 'OVA' || f === 'SPECIAL'; } },
        { key: 'movie', label: 'Films', test: function (f) { return f === 'MOVIE'; } },
        { key: 'short', label: 'Shorts', test: function (f) { return f === 'TV_SHORT'; } }
    ];
    var FORMAT_LABEL = { TV: 'TV', TV_SHORT: 'Short', MOVIE: 'Film', ONA: 'ONA', OVA: 'OVA', SPECIAL: 'Special', MUSIC: 'Music' };
    var STATUS_LABEL = { RELEASING: 'Airing', FINISHED: 'Finished', NOT_YET_RELEASED: 'Not yet aired', CANCELLED: 'Cancelled', HIATUS: 'On hiatus' };

    var state = {
        userId: null,
        data: null,
        loadedAt: 0,
        loading: null,
        error: null,
        updating: false,
        queueOpen: false,
        season: 'current', // or 'last', 'next'
        format: 'all',
        text: '',
        missingOnly: false,
        sent: {}, // AniList id -> until when a request counts that Sonarr, Radarr and the library do not show yet
        busy: {}, // AniList id -> true while a request is running
        urlOpened: null,
        lastPopstate: 0
    };

    // ---------- Helpers ----------

    /** Creates an element. Texts are always set as text, never as HTML. */
    function el(tag, props) {
        var node = document.createElement(tag);
        Object.keys(props || {}).forEach(function (key) {
            var value = props[key];
            if (value === undefined || value === null || value === false) return;
            if (key === 'class') node.className = value;
            else if (key === 'text') node.textContent = value;
            else if (key.slice(0, 2) === 'on') node.addEventListener(key.slice(2), value);
            else node.setAttribute(key, value === true ? '' : value);
        });
        for (var i = 2; i < arguments.length; i++) {
            [].concat(arguments[i]).forEach(function (child) {
                if (child) node.appendChild(typeof child === 'string' ? document.createTextNode(child) : child);
            });
        }
        return node;
    }

    // Only touch classes when needed: every change wakes the MutationObserver.
    function setClass(node, cls, on) {
        if (node.classList.contains(cls) !== on) node.classList.toggle(cls, on);
    }

    function session(key, value) {
        try {
            if (value === undefined) return sessionStorage.getItem(key);
            if (sessionStorage.getItem(key) !== value) sessionStorage.setItem(key, value);
        } catch (e) { /* storage may be blocked */ }
        return null;
    }

    function client() {
        return window.ApiClient;
    }

    function ready() {
        var c = client();
        return !!(c && c.accessToken && c.accessToken() && c.getCurrentUserId && c.getCurrentUserId());
    }

    function api(method, path, body) {
        var options = { method: method, headers: { Authorization: 'MediaBrowser Token="' + client().accessToken() + '"' } };
        if (body !== undefined) {
            options.headers['Content-Type'] = 'application/json';
            options.body = JSON.stringify(body);
        }
        return attempt(0);

        // Reading is tried again when the answer fails on the way, e.g. while Jellyfin starts; a change never is
        function attempt(n) {
            function again() {
                return new Promise(function (done) { setTimeout(done, 700 * (n + 1)); }).then(function () { return attempt(n + 1); });
            }
            var may = method === 'GET' && n < 2;
            return fetch(client().getUrl('AnimeSeason/' + path), options).then(function (res) {
                if (may && [502, 503, 504].indexOf(res.status) !== -1) return again();
                return res.json().catch(function () { return null; }).then(function (answer) {
                    if (res.status === 401) throw new Error(t('Your sign-in has run out. Please sign in to Jellyfin again.'));
                    if (!res.ok) throw new Error(answer && answer.message ? tr(answer.message) : t('The server answered with error {0}.', res.status));
                    return answer;
                });
            }, function () {
                if (may) return again();
                throw new Error(t('Jellyfin cannot be reached.'));
            });
        }
    }

    function toast(text, bad) {
        var node = el('div', { class: 'asToast' + (bad ? ' asBad' : ''), role: 'status', text: text });
        // An open dialog covers everything else on the page
        (document.querySelector('.asDialog[open]') || document.body).appendChild(node);
        setTimeout(function () { node.remove(); }, bad ? 7000 : 4000);
    }

    function safeUrl(url) {
        return /^https?:\/\//.test(url || '') ? url : null;
    }

    function imageUrl(url) {
        return /^(https:\/\/|data:image\/)/.test(url || '') ? url : null;
    }

    function dateText(date) {
        var p = (date || '').split('-');
        if (p.length < 2) return '';
        var full = p.length === 3;
        return new Date(Number(p[0]), Number(p[1]) - 1, full ? Number(p[2]) : 1)
            .toLocaleDateString(lang(), full ? { day: 'numeric', month: 'short', year: 'numeric' } : { month: 'short', year: 'numeric' });
    }

    function episodesText(item) {
        if (!item.episodes || item.format === 'MOVIE') return '';
        return item.episodes === 1 ? t('1 episode') : t('{0} episodes', item.episodes);
    }

    // ---------- Data ----------

    function load(force) {
        // What is on its way may be older than the change that asks for a reload
        if (state.loading) return force ? state.loading.then(function () { return load(true); }) : state.loading;
        if (!force && state.data && Date.now() - state.loadedAt < MAX_AGE) return Promise.resolve();
        var userId = state.userId;
        var changed = false;
        // A request changes the cards here first, so then the whole answer is needed
        var version = state.data && !Object.keys(state.sent).length ? state.data.version : '';
        state.loading = api('GET', 'Seasons' + (version ? '?version=' + encodeURIComponent(version) : '')).then(function (data) {
            if (userId !== state.userId) return; // another user signed in meanwhile
            changed = !!state.error;
            state.updating = !!data.updating;
            state.loadedAt = Date.now();
            state.error = null;
            misses = 0;
            if (data.unchanged) return;
            keepSent(data);
            changed = true;
            state.data = data;
        }).catch(function (err) {
            if (userId !== state.userId) return;
            state.updating = false;
            // One miss goes unnoticed while there is something to show
            if (state.data && ++misses < 3) return;
            changed = state.error !== err.message;
            state.error = err.message;
        }).then(function () {
            state.loading = null;
            if (changed) render(); // else it would only flicker
            askAgain();
        });
        return state.loading;
    }

    // The tab follows Sonarr and the library by itself; sooner while titles are still being matched
    var rounds = 0;
    var quick = 0;
    var misses = 0;
    var again = null;
    function askAgain() {
        clearTimeout(again);
        // updating: the server is reading Sonarr again, so its answer is a moment old
        quick = state.updating ? quick + 1 : 0;
        if (state.data) again = setTimeout(refresh, state.updating && quick < 4 ? 1500 : state.data.resolving && rounds < 60 ? 3000 : REFRESH);
    }

    function refresh() {
        // Not under an open dialog or a running request, and only while somebody looks
        if (document.hidden || document.querySelector('.asDialog[open]') || !visibleContent() || Object.keys(state.busy).length) {
            askAgain();
            return;
        }
        rounds = state.data && state.data.resolving ? rounds + 1 : 0;
        load(true);
    }

    document.addEventListener('visibilitychange', function () { if (!document.hidden) refresh(); });

    function matches(item) {
        if (state.missingOnly && (item.state === 'present' || item.state === 'requested')) return false;
        var format = FORMATS.filter(function (f) { return f.key === state.format; })[0];
        if (!format.test(item.format)) return false;
        var text = state.text.trim().toLowerCase();
        return !text || [item.title, item.titleRomaji, item.titleNative, item.studio].concat(item.genres).join('\n').toLowerCase().indexOf(text) !== -1;
    }

    // ---------- Page ----------

    function visibleContent() {
        var page = homeActive();
        return page ? page.querySelector('.asTabContent.is-active') : null;
    }

    function render() {
        var content = visibleContent();
        if (!content) return;
        var page = content.querySelector('.asPage');
        if (!page) {
            page = el('div', { class: 'asPage' }, el('div', { class: 'asQueueBox' }), el('div', { class: 'asTop' }), el('div', { class: 'asFilters' }), el('div', { class: 'asGrid' }));
            content.appendChild(page);
            buildFilters(page.querySelector('.asFilters'));
        }
        renderTop(page.querySelector('.asTop'));
        renderQueue(page.querySelector('.asQueueBox'));
        page.querySelector('.asFilters').hidden = !state.data;
        renderGrid(page.querySelector('.asGrid'));
    }

    /** AniList may not have answered for the chosen season. */
    function shownSeason() {
        var seasons = state.data.seasons;
        return seasons.filter(function (s) { return s.when === state.season; })[0] || seasons.filter(function (s) { return s.when === 'current'; })[0] || seasons[0];
    }

    function renderTop(top) {
        var data = state.data;
        top.textContent = '';
        if (!data) return;
        var shown = shownSeason();
        top.appendChild(el('div', { class: 'asSeasons' }, data.seasons.map(function (season) {
            return el('button', {
                type: 'button',
                class: 'asPill',
                'aria-pressed': String(season === shown),
                onclick: function () { state.season = season.when; render(); }
            }, tr(season.label), el('small', { text: t(season.when) + ' · ' + season.items.length }));
        }), data.finishEnabled && el('button', { type: 'button', class: 'asPlain asFinish', text: t('Check Finish now'), onclick: runFinish })));
        data.warnings.map(tr).concat(data.seerr === 'off' && data.seriesVia !== 'sonarr' ? t(data.isAdmin ? 'Requests are not set up yet. Set up Sonarr or Seerr in the plugin settings.' : 'Requests are not set up.') : []).forEach(function (note) {
            top.appendChild(el('p', { class: 'asNote', text: note }));
        });
        if (state.error) top.appendChild(el('p', { class: 'asNote', text: t('Not updated: {0}', state.error) }));
    }

    // Built once, so typing keeps its focus while the cards change.
    function buildFilters(bar) {
        var formats = el('div', { class: 'asFormats' }, FORMATS.map(function (format) {
            return el('button', {
                type: 'button',
                class: 'asPill asSmall',
                'aria-pressed': String(format.key === state.format),
                text: t(format.label),
                onclick: function (e) {
                    state.format = format.key;
                    formats.querySelectorAll('button').forEach(function (b) { b.setAttribute('aria-pressed', String(b === e.currentTarget)); });
                    render();
                }
            });
        }));
        var search = el('input', {
            type: 'search',
            class: 'asInput',
            placeholder: t('Title, genre or studio'),
            'aria-label': t('Filter by title, genre or studio'),
            oninput: function () { state.text = search.value; render(); }
        });
        search.value = state.text;
        // Jellyfin has keyboard shortcuts on the page
        search.addEventListener('keydown', function (e) { e.stopPropagation(); });
        var missing = el('input', { type: 'checkbox', class: 'asMissing', onchange: function () { state.missingOnly = missing.checked; render(); } });
        missing.checked = state.missingOnly;
        bar.appendChild(formats);
        bar.appendChild(search);
        bar.appendChild(el('label', { class: 'asCheck' }, missing, t('only missing')));
    }

    // Cards that did not change stay as they are, so nothing flickers
    var cards = {};
    function cardOf(item) {
        var key = JSON.stringify([item, state.busy[item.aniListId], state.data.seriesVia, state.data.seerr, state.data.canRequestFilms, queueEntry(item), lang()]);
        var old = cards[item.aniListId];
        return old && old.key === key ? old : { key: key, node: cardFor(item) };
    }

    function renderGrid(grid) {
        if (!state.data) {
            grid.textContent = '';
            if (!state.error) {
                for (var i = 0; i < 14; i++) grid.appendChild(el('div', { class: 'asSkeleton', 'aria-hidden': 'true' }));
                return;
            }
            grid.appendChild(state.error
                ? el('div', { class: 'asEmpty' }, el('p', { text: state.error }), el('button', { type: 'button', class: 'asPlain', text: t('Try again'), onclick: function () { state.error = null; load(true); render(); } }))
                : el('p', { class: 'asEmpty', text: t('Loading the season …') }));
            return;
        }
        var season = shownSeason();
        var items = season.items.filter(matches);
        var next = {};
        var nodes = items.map(function (item) { return (next[item.aniListId] = cardOf(item)).node; });
        cards = next;
        Array.prototype.slice.call(grid.children).forEach(function (old) { if (nodes.indexOf(old) === -1) old.remove(); });
        nodes.forEach(function (node, at) { if (grid.children[at] !== node) grid.insertBefore(node, grid.children[at] || null); });
        if (!items.length) grid.appendChild(el('p', { class: 'asEmpty', text: t(season.items.length ? 'No title matches this filter.' : 'AniList lists no titles for this season yet.') }));
    }

    function poster(item) {
        var image = imageUrl(item.cover);
        var box = el('span', { class: 'asImage' }, image && el('img', { src: image, alt: '', loading: 'lazy', referrerpolicy: 'no-referrer' }));
        if (/^#[0-9a-f]{3,8}$/i.test(item.color)) box.style.backgroundColor = item.color;
        return box;
    }

    // The cards look like those of the Silo plugin
    function cardFor(item) {
        var stripe = /^#[0-9a-f]{3,8}$/i.test(item.color) ? item.color : null;
        var card = el('article', { class: 'asCard', 'data-as-id': item.aniListId },
            el('button', { type: 'button', class: 'asPoster', 'aria-label': t('About {0}', item.title), onclick: function () { openInfo(item); } },
                poster(item),
                tagsFor(item)),
            el('div', { class: 'asCardBody' },
                el('h3', { class: 'asTitle', title: item.title, text: item.title }),
                item.titleRomaji && el('p', { class: 'asMeta', text: item.titleRomaji }),
                item.genres.length > 0 && el('p', { class: 'asMeta', text: item.genres.slice(0, 3).join(' · ') }),
                el('p', { class: 'asMeta asTwoLines', text: [item.studio, dateText(item.start), episodesText(item)].filter(Boolean).join(' · ') }),
                buttonFor(item)));
        if (stripe) card.style.borderTopColor = stripe;
        return card;
    }

    /**
     * Every tag has its fixed place on the cover. Both lines at the bottom are on every card, so
     * nothing moves from card to card.
     */
    function tagsFor(item) {
        var film = isFilm(item);
        var there = item.inLibrary || item.state === 'present' || item.arrHave > 0;
        var state = item.state === 'present' || item.state === 'requested' ? ['asInfoBadge', stateText(item)]
            : item.queue ? ['asQueued', t('In the queue'), queueNote(queueEntry(item))]
            : item.checking ? ['', t('Checking …')]
            : item.special ? ['asInfoBadge', stateText(item)]
            : item.unlisted ? ['asWarn', t('Not listed')]
            : ['', t('Not requested')];
        return [
            el('span', { class: 'asTagsTop' },
                el('span', { class: 'asTag', text: t(FORMAT_LABEL[item.format] || item.format || '?') }),
                item.score > 0 && el('span', { class: 'asTag', text: item.score + '%' })),
            el('span', { class: 'asTagsBottom' },
                el('span', { class: 'asTag ' + (there ? 'asOk' : 'asOff'), text: t(film ? (there ? 'Film there' : 'Film not there') : there ? 'Series there' : 'Series not there') }),
                el('span', { class: 'asTag ' + state[0], title: state[2], text: state[1] }))
        ];
    }

    /** "Available · 12/12 episodes"; without the count where it is unknown or makes no sense. */
    function stateText(item) {
        var present = item.state === 'present';
        var text = t(present ? 'Available' : item.state === 'requested' ? (item.direct ? 'In Sonarr' : 'Requested') : 'Special');
        var have = present ? item.have : item.arrHave;
        var total = present ? item.total : item.arrTotal;
        if (isFilm(item) || (!present && !item.direct)) return text;
        return text + (total > 0 ? ' · ' + t('{0}/{1} ep.', have, total) : have > 0 ? ' · ' + (have === 1 ? t('1 episode') : t('{0} episodes', have)) : '');
    }

    function isFilm(item) {
        return item.format === 'MOVIE' || !!item.target && item.target.mediaType === 'movie';
    }

    function buttonFor(item) {
        var text, locked = true;
        var direct = item.direct && state.data.seriesVia === 'sonarr';
        if (item.queue && direct && !state.busy[item.aniListId]) {
            return el('button', { type: 'button', class: 'asButton asQueuedButton', title: queueNote(queueEntry(item)), text: t('In the queue'), onclick: function () { openQueued(item); } });
        }
        if (state.busy[item.aniListId]) {
            text = state.busy[item.aniListId];
        } else if (item.state === 'present') {
            text = stateText(item);
            locked = !direct;
        } else if (item.state === 'requested') {
            text = stateText(item);
            locked = !direct;
        } else {
            text = item.special ? stateText(item)
                : t(item.checking ? 'Checking …' : item.unlisted ? (direct ? 'Reserve' : 'Not listed yet') : item.state === 'unmapped' ? 'Search & request' : 'Request');
            locked = item.checking || (item.direct ? !direct : !(isFilm(item) ? state.data.canRequestFilms : item.target ? state.data.seriesVia === 'seerr' : state.data.seerr === 'ok' && (state.data.canRequestFilms || state.data.seriesVia === 'seerr')));
        }
        return el('button', {
            type: 'button',
            class: 'asButton' + ((item.state === 'missing' || item.state === 'unmapped') && !item.checking && !item.unlisted && !item.special ? ' asPrimary' : ''),
            disabled: locked,
            title: item.special && direct ? t('TheTVDB lists this under the specials of its series. Click for details.') : item.unlisted && !item.checking && direct ? t('TheTVDB does not seem to list this yet. Click to reserve it or to look yourself.') : null,
            text: text,
            onclick: function () {
                if (item.direct) openSonarr(item);
                else if (item.state === 'unmapped') openSearch(item);
                else if (item.target.mediaType === 'movie') send(item, { mediaType: 'movie', tmdbId: item.target.tmdbId, seasons: [] });
                else openSeasons(item, item.target);
            }
        });
    }

    // ---------- Requests ----------

    /** Sends a request; the card changes only after the server has confirmed it. */
    function send(item, body, path) {
        if (state.busy[item.aniListId]) return;
        var userId = state.userId;
        state.busy[item.aniListId] = t('Requesting …');
        render();
        var slow = setTimeout(function () {
            state.busy[item.aniListId] = t('Still working …');
            render();
        }, SLOW);
        api('POST', path || 'Requests', body).then(function (outcome) {
            if (!outcome.ok) throw new Error(tr(outcome.message));
            toast(item.title + ': ' + tr(outcome.message));
            if (userId !== state.userId) return;
            // Sonarr's own numbers are better than a guess, so ask for them again
            if (path) return load(true);
            markRequested(item.aniListId);
        }).catch(function (err) {
            toast(item.title + ': ' + err.message, true);
        }).then(function () {
            clearTimeout(slow);
            delete state.busy[item.aniListId];
            render();
        });
    }

    /** The server only knows Sonarr, Radarr and the library; a request in Seerr may still wait for approval. */
    function keepSent(data) {
        data.seasons.forEach(function (season) {
            season.items.forEach(function (item) {
                if (!state.sent[item.aniListId]) return;
                if (item.state === 'present' || item.state === 'requested' || Date.now() > state.sent[item.aniListId]) delete state.sent[item.aniListId];
                else item.state = 'requested';
            });
        });
    }

    function markRequested(id) {
        state.sent[id] = Date.now() + 60 * 60 * 1000;
        // The data may have been loaded again meanwhile
        state.data.seasons.forEach(function (season) {
            season.items.forEach(function (item) {
                if (item.aniListId === id && item.state !== 'present') item.state = 'requested';
            });
        });
    }

    // ---------- Dialogs ----------

    function openDialog(title) {
        document.querySelectorAll('.asDialog').forEach(function (old) { old.remove(); });
        var body = el('div', { class: 'asDialogBody' });
        var foot = el('div', { class: 'asDialogFoot' });
        var dialog = el('dialog', { class: 'asDialog', 'aria-label': title }, body, foot);
        dialog.addEventListener('close', function () { dialog.remove(); refresh(); });
        dialog.addEventListener('keydown', function (e) { e.stopPropagation(); });
        dialog.addEventListener('click', function (e) { if (e.target === dialog) dialog.close(); }); // backdrop
        foot.appendChild(el('button', { type: 'button', class: 'asPlain', text: t('Close'), onclick: function () { dialog.close(); } }));
        document.body.appendChild(dialog);
        dialog.showModal();
        return { dialog: dialog, body: body, foot: foot };
    }

    function openInfo(item) {
        var d = openDialog(item.title);
        var facts = [
            ['Romaji', item.titleRomaji],
            ['Japanese', item.titleNative],
            ['Format', t(FORMAT_LABEL[item.format] || item.format)],
            ['Status', t(STATUS_LABEL[item.status] || item.status)],
            ['Start', dateText(item.start)],
            ['Episodes', item.format === 'MOVIE' ? '' : item.episodes || ''],
            ['Studio', item.studio],
            ['Score', item.score ? item.score + ' %' : ''],
            ['Genres', item.genres.join(', ')]
        ].filter(function (f) { return f[1]; });
        d.body.appendChild(el('div', { class: 'asInfo' },
            poster(item),
            el('div', {},
                el('h2', { text: item.title }),
                el('dl', {}, facts.map(function (f) { return el('div', {}, el('dt', { text: t(f[0]) }), el('dd', { text: String(f[1]) })); })),
                el('p', { class: 'asLinks' },
                    safeUrl(item.siteUrl) && el('a', { href: item.siteUrl, target: '_blank', rel: 'noopener noreferrer', text: 'AniList' }),
                    item.malId > 0 && el('a', { href: 'https://myanimelist.net/anime/' + item.malId, target: '_blank', rel: 'noopener noreferrer', text: 'MyAnimeList' }),
                    item.arrLink && safeUrl(item.arrLink.url) && el('a', { href: item.arrLink.url, target: '_blank', rel: 'noopener noreferrer', text: item.arrLink.service })))));
        if (item.description) d.body.appendChild(el('p', { class: 'asDescription', text: item.description }));
        var button = buttonFor(item);
        button.addEventListener('click', function () {
            // The next step opens its own dialog; a film is sent right away
            if (item.target && item.target.mediaType === 'movie') d.dialog.close();
        });
        d.foot.appendChild(button);
    }

    function openSeasons(item, target, heading) {
        var d = openDialog(t('Pick a season'));
        d.body.appendChild(el('h2', { text: heading || item.title }));
        var status = el('p', { class: 'asMeta', text: t('Loading the seasons …') });
        d.body.appendChild(status);
        api('GET', 'Series/' + target.tmdbId).then(function (seasons) {
            status.remove();
            var wanted = seasons.filter(function (s) { return s.number === target.season; })[0];
            if (target.season > 0 && !wanted) {
                d.body.appendChild(el('p', { class: 'asNote', text: t('TMDB does not list season {0} yet. Try again later or pick another season.', target.season) }));
            } else if (target.guessed || !target.season) {
                d.body.appendChild(el('p', { class: 'asNote', text: t('The season is not certain. Please check.') }));
            }
            var ok = el('button', { type: 'button', class: 'asButton asPrimary', text: t('Request'), disabled: true });
            var boxes = seasons.map(function (s) {
                var box = el('input', { type: 'checkbox', value: s.number, disabled: !s.requestable, onchange: update });
                box.checked = s.requestable && s === wanted;
                return box;
            });
            function chosen() {
                return boxes.filter(function (b) { return b.checked; }).map(function (b) { return Number(b.value); });
            }
            function update() { ok.disabled = !chosen().length; }
            d.body.appendChild(el('div', { class: 'asList' }, seasons.map(function (s, i) {
                return el('label', { class: 'asRow' }, boxes[i], el('span', { text: tr(s.name) }),
                    el('small', { text: s.requestable ? (s.episodes ? t('{0} episodes', s.episodes) : t('episodes unknown')) : t('available or requested') }));
            })));
            if (!seasons.length) d.body.appendChild(el('p', { class: 'asEmpty', text: t('TMDB lists no season yet.') }));
            ok.addEventListener('click', function () {
                var numbers = chosen();
                d.dialog.close();
                send(item, { mediaType: 'tv', tmdbId: target.tmdbId, seasons: numbers });
            });
            d.foot.appendChild(ok);
            update();
        }).catch(function (err) {
            status.textContent = err.message;
        });
    }

    function openSearch(item) {
        searchDialog(item, t('Search in Seerr'), function (query) {
            return api('GET', 'Search?query=' + encodeURIComponent(query)).then(function (hits) {
                return hits.filter(function (hit) { return hit.mediaType === 'movie' ? state.data.canRequestFilms : state.data.seriesVia === 'seerr'; }).map(function (hit) {
                    var text = hit.title + (hit.year ? ' (' + hit.year + ')' : '');
                    return el('button', { type: 'button', class: 'asRow', onclick: function () { choose(hit, text); } },
                        el('span', { class: 'asThumb' }, hit.poster && /^\/[\w.-]+$/.test(hit.poster) && el('img', { src: TMDB_IMAGE + hit.poster, alt: '', loading: 'lazy', referrerpolicy: 'no-referrer' })),
                        el('span', { text: text }),
                        el('small', { text: t(hit.mediaType === 'movie' ? 'Film' : 'Series') }));
                });
            });
        });

        function choose(hit, text) {
            if (hit.mediaType === 'tv') {
                openSeasons(item, { tmdbId: hit.tmdbId, season: 0, guessed: true }, text);
                return;
            }
            var c = openDialog(t('Request film'));
            c.body.appendChild(el('h2', { text: text }));
            c.body.appendChild(el('p', { text: t('Request this film?') }));
            c.foot.appendChild(el('button', {
                type: 'button',
                class: 'asButton asPrimary',
                text: t('Request'),
                onclick: function () {
                    c.dialog.close();
                    send(item, { mediaType: 'movie', tmdbId: hit.tmdbId, seasons: [] });
                }
            }));
        }
    }

    /** Lets the user pick an entry; find promises one button per hit. */
    function searchDialog(item, title, find, queue) {
        var d = openDialog(title);
        var input = el('input', { type: 'search', class: 'asInput', 'aria-label': t('Title') });
        input.value = item.title;
        var results = el('div', { class: 'asList' });
        var latest = 0;
        d.body.appendChild(el('h2', { text: t('Pick the right title') }));
        d.body.appendChild(el('p', { class: 'asMeta', text: item.title + (item.titleRomaji ? ' · ' + item.titleRomaji : '') }));
        d.body.appendChild(el('form', { class: 'asSearch', onsubmit: function (e) { e.preventDefault(); search(); } }, input, el('button', { type: 'submit', class: 'asButton', text: t('Search') })));
        d.body.appendChild(results);
        if (queue) {
            d.body.appendChild(el('p', { class: 'asNote', text: t('Not on TheTVDB yet? Put it in the queue instead.') }));
            d.foot.appendChild(queueButton(d, item, 0));
        }

        function search() {
            var turn = ++latest;
            results.textContent = t('Searching …');
            find(input.value).then(function (rows) {
                if (turn !== latest) return;
                results.textContent = rows.length ? '' : t('Nothing found. Try another title.');
                rows.forEach(function (row) { results.appendChild(row); });
            }).catch(function (err) {
                if (turn === latest) results.textContent = err.message;
            });
        }

        search();
    }

    // ---------- Series straight to Sonarr ----------

    /** Seasons as TheTVDB and Sonarr count them. Without a certain match the search opens instead. */
    function openSonarr(item, tvdbId) {
        var d = openDialog(t('Pick a season'));
        d.body.appendChild(el('h2', { text: item.title }));
        var status = el('p', { class: 'asMeta', text: t('Asking Sonarr …') });
        d.body.appendChild(status);
        api('GET', 'Sonarr/Match?aniListId=' + item.aniListId + (tvdbId ? '&tvdbId=' + tvdbId : '')).then(function (match) {
            if (!d.dialog.open) return; // closed or replaced meanwhile
            if (!match.series) {
                searchSonarr(item);
                return;
            }
            showSeries(d, item, match, !!tvdbId);
        }).catch(function (err) {
            status.textContent = err.message;
        });
    }

    function searchSonarr(item) {
        searchDialog(item, t('Search TheTVDB'), function (query) {
            return api('GET', 'Sonarr/Search?query=' + encodeURIComponent(query)).then(function (hits) {
                return hits.map(function (hit) {
                    return el('button', { type: 'button', class: 'asRow', onclick: function () { openSonarr(item, hit.tvdbId); } },
                        el('span', { text: withYear(hit) }),
                        el('small', { text: hit.inSonarr ? t('In Sonarr') : '' }));
                });
            });
        }, !item.queue && item.state !== 'present' && item.state !== 'requested');
    }

    function withYear(series) {
        return series.title + (series.year && series.title.indexOf('(' + series.year + ')') === -1 ? ' (' + series.year + ')' : '');
    }

    function showSeries(d, item, match, picked) {
        var series = match.series;
        d.body.textContent = '';
        d.body.appendChild(el('h2', { text: withYear(series) }));
        d.body.appendChild(el('p', { class: 'asMeta', text: 'AniList: ' + item.title }));
        if (series.overview) d.body.appendChild(el('p', { class: 'asOverview', text: series.overview }));

        var own = match.seasons.filter(function (s) { return s.number === match.season; })[0];
        var open = match.seasons.filter(function (s) { return !s.monitored; });
        // Nothing to request yet, so the title can wait in the queue
        var reserve = !match.special && !match.taken && !match.canTake && !item.queue && item.state !== 'present' && item.state !== 'requested' && (match.missing || !match.seasons.length);
        var hint = match.special ? specialText(match)
            : reserve && !open.length ? t('TheTVDB does not list this title yet. Put it in the queue: the plugin then looks every hour and requests it in Sonarr as soon as it is listed.')
            : !match.seasons.length ? t('TheTVDB lists no season of this series yet. Please try again later.')
            : match.taken ? t('TheTVDB does not list this season yet. Sonarr monitors new seasons of this series by itself. Nothing to do.')
            : match.canTake && !open.length ? t('TheTVDB does not list this season yet. Request it all the same: Sonarr then monitors new seasons of this series and takes it once it is listed.')
            : match.missing && !open.length ? t('TheTVDB does not seem to list this season yet. Please try again later.')
            : !open.length ? ''
            : match.missing ? t('TheTVDB does not seem to list this season yet. Only pick one if you want exactly that.')
            : !own ? t('It is not known which season this is. Please pick the right one.')
            : match.guessed ? t('The season is not certain. Please check.')
            : series.inSonarr && !own.monitored ? t('This series is already in Sonarr. The picked season is switched on, and Sonarr will monitor new seasons by itself.') : '';
        if (hint) d.body.appendChild(el('p', { class: 'asNote', text: hint }));
        if (match.seasons.length && !open.length && !match.missing) {
            d.body.appendChild(el('p', { class: 'asMeta', text: own && own.total
                ? t('Already monitored in Sonarr: {0} of {1} episodes are there. Nothing to do.', own.files, own.total)
                : t('Already monitored in Sonarr. Nothing to do.') }));
        }

        var boxes = match.seasons.map(function (s) {
            var box = el('input', { type: 'checkbox', value: s.number, disabled: s.monitored, onchange: update });
            box.checked = !s.monitored && s === own;
            return box;
        });
        function chosen() {
            return boxes.filter(function (b) { return b.checked; }).map(function (b) { return Number(b.value); });
        }
        var ok = el('button', { type: 'button', class: 'asButton asPrimary', text: t('Request') });
        var later = !open.length && !!match.canTake; // nothing to pick, but Sonarr can take the season later
        function update() { ok.disabled = !later && !chosen().length; }
        d.body.appendChild(el('div', { class: 'asList' }, match.seasons.map(function (s, i) {
            return el('label', { class: 'asRow' }, boxes[i], el('span', { text: t('Season {0}', s.number) }),
                el('small', { text: [s.total ? t('{0} of {1} episodes', s.files, s.total) : '', s.monitored ? t('monitored') : ''].filter(Boolean).join(' · ') }));
        })));
        d.body.appendChild(el('p', { class: 'asLinks' },
            safeUrl(series.url) && el('a', { href: series.url, target: '_blank', rel: 'noopener noreferrer', text: t('Open in Sonarr') }),
            el('button', { type: 'button', class: 'asPlain', text: t('Wrong series? Search'), onclick: function () { turnDown(item, series.tvdbId); searchSonarr(item); } })));
        if (match.special ? picked : series.inSonarr && match.seasons.length && (picked || !own)) d.body.appendChild(linkRow(d, item, match));
        if (reserve) {
            if (open.length) d.body.appendChild(el('p', { class: 'asNote', text: t('TheTVDB does not list this title yet. Put it in the queue: the plugin then looks every hour and requests it in Sonarr as soon as it is listed.') }));
            d.foot.appendChild(queueButton(d, item, picked ? series.tvdbId : 0));
        }
        if (!open.length && !later) return;
        ok.addEventListener('click', function () {
            var numbers = chosen();
            d.dialog.close();
            send(item, { aniListId: item.aniListId, tvdbId: series.tvdbId, seasons: numbers, link: false, newSeasons: later }, 'Sonarr/Requests');
        });
        d.foot.appendChild(ok);
        update();
    }

    // ---------- Queue: titles waiting for TheTVDB ----------

    function queueEntry(item) {
        var queue = state.data.queue;
        return queue ? queue.entries.filter(function (e) { return e.aniListId === item.aniListId; })[0] : undefined;
    }

    function queueNote(entry) {
        return entry && entry.note ? tr(entry.note) : t('Not on TheTVDB yet. Waiting for the entry there.');
    }

    function ago(date) {
        var minutes = Math.max(0, Math.round((Date.now() - new Date(date)) / 60000));
        var words = new Intl.RelativeTimeFormat(lang(), { numeric: 'auto' });
        return minutes < 60 ? words.format(-minutes, 'minute') : minutes < 48 * 60 ? words.format(-Math.round(minutes / 60), 'hour') : words.format(-Math.round(minutes / 1440), 'day');
    }

    function queueTimes(entry) {
        return [entry.start && t('starts {0}', dateText(entry.start)), t('since {0}', dateText(entry.added.slice(0, 10))), entry.by,
            entry.checked ? t('last checked {0}', ago(entry.checked)) : t('not checked yet')].filter(Boolean).join(' · ');
    }

    // Series the user has turned down for a title; the queue must not take them
    var turnedDown = {};
    function turnDown(item, tvdbId) {
        turnedDown[item.aniListId] = (turnedDown[item.aniListId] || []).filter(function (id) { return id !== tvdbId; }).concat(tvdbId);
    }

    function queueButton(d, item, tvdbId) {
        return el('button', { type: 'button', class: 'asButton asQueuedButton', text: t('Put in the queue'), onclick: function () {
            d.dialog.close();
            send(item, { action: 'add', aniListId: item.aniListId, tvdbId: tvdbId, not: (turnedDown[item.aniListId] || []).filter(function (id) { return id !== tvdbId; }) }, 'Queue');
        } });
    }

    function removeButton(entry, close) {
        return el('button', { type: 'button', class: 'asPlain' + (close ? '' : ' asSmall'), 'aria-label': t('Take out') + ': ' + entry.title, text: t('Take out'), onclick: function (e) {
            e.currentTarget.disabled = true;
            if (close) close();
            send({ aniListId: entry.aniListId, title: entry.title }, { action: 'remove', aniListId: entry.aniListId }, 'Queue');
        } });
    }

    function checkQueue(button, aniListId) {
        button.disabled = true;
        button.textContent = t('Checking now …');
        api('POST', 'Queue', { action: 'check', aniListId: aniListId || 0 }).then(function (outcome) {
            toast(tr(outcome.message), !outcome.ok);
            return load(true);
        }).catch(function (err) {
            toast(err.message, true);
        }).then(function () {
            button.disabled = false;
            button.textContent = t('Check now');
        });
    }

    function openQueued(item) {
        var entry = queueEntry(item);
        if (!entry) return;
        var d = openDialog(t('In the queue'));
        function close() { d.dialog.close(); }
        d.body.appendChild(el('h2', { text: item.title }));
        d.body.appendChild(el('p', { class: 'asNote', text: queueNote(entry) }));
        d.body.appendChild(el('p', { text: t('The plugin looks every hour. As soon as TheTVDB lists the title for certain, it is requested in Sonarr by itself.') }));
        d.body.appendChild(el('p', { class: 'asMeta', text: queueTimes(entry) }));
        d.body.appendChild(el('p', { class: 'asLinks' }, el('button', { type: 'button', class: 'asPlain', text: t('Look yourself'), onclick: function () { openSonarr(item, entry.tvdbId); } })));
        if (entry.canRemove) d.foot.appendChild(removeButton(entry, close));
        var check = el('button', { type: 'button', class: 'asButton asQueuedButton', text: t('Check now'), onclick: function () { close(); checkQueue(check, item.aniListId); } });
        d.foot.appendChild(check);
    }

    var queueShown = '';
    function renderQueue(box) {
        var queue = state.data && state.data.queue;
        box.hidden = !queue || !queue.entries.length && !queue.done.length;
        var key = JSON.stringify([queue, lang(), Math.floor(Date.now() / 60000)]); // the times say "5 minutes ago"
        if (box.hidden || key === queueShown && box.firstChild) return;
        queueShown = key;
        var needy = queue.entries.filter(function (e) { return e.state === 'unsure' || e.state === 'special'; }).length;
        var items = [].concat.apply([], state.data.seasons.map(function (s) { return s.items; }));
        var check = el('button', { type: 'button', class: 'asPlain asSmall', text: t('Check now'), onclick: function () { checkQueue(check); } });
        var details = el('details', { class: 'asQueue', open: state.queueOpen, ontoggle: function () { state.queueOpen = details.open; } },
            el('summary', {}, el('strong', { text: t('Queue') }), el('span', { class: 'asCount', text: String(queue.entries.length) }),
                el('small', { text: needy ? t('Needs you') + ': ' + needy : t(queue.entries.length ? 'waiting for TheTVDB' : 'Nothing is waiting right now.') })),
            el('div', { class: 'asQueueList' }, queue.entries.map(function (entry) {
                var item = items.filter(function (i) { return i.aniListId === entry.aniListId; })[0];
                var image = imageUrl(entry.cover);
                return el('div', { class: 'asQueueRow' },
                    el('span', { class: 'asQueueImage' }, image && el('img', { src: image, alt: '', loading: 'lazy', referrerpolicy: 'no-referrer' })),
                    el('div', {}, el('span', { text: entry.title }),
                        el('small', { class: entry.note ? 'asAlert' : null, text: queueNote(entry) }),
                        el('small', { text: queueTimes(entry) })),
                    item && (entry.state === 'unsure' || entry.state === 'special') && el('button', { type: 'button', class: 'asPlain asSmall', text: t('Look yourself'), onclick: function () { openSonarr(item, entry.tvdbId); } }),
                    entry.canRemove && removeButton(entry));
            }), el('p', { class: 'asMeta asQueueFoot' }, queue.entries.length > 0 && check,
                queue.done.length > 0 && el('span', { text: t('Requested lately: {0}', queue.done.map(function (d) { return d.title; }).join(', ')) }))));
        box.textContent = '';
        box.appendChild(details);
    }

    /** Where a special is in Sonarr and how far; it is not requested here. */
    function specialText(match) {
        var s = match.specialEpisodes || { total: 0 };
        var text = [t('This is a special.')];
        if (s.total > 0) {
            text.push(s.total > 1 ? t('In Sonarr these are episodes {0} to {1} of the specials; {2} of {3} are there.', s.from, s.from + s.total - 1, s.files, s.total)
                : t('In Sonarr this is episode {0} of the specials; {1} of {2} is there.', s.from, s.files, s.total));
        }
        text.push(s.total > 0 && s.files >= s.total ? t('Nothing to do.')
            : s.wanted ? t('What is missing is monitored. Nothing to do.')
            : s.files > 0 && !s.total ? t('Its first episode is there. How many there will be is not known yet.')
            : s.total > 0 && !s.missing ? t('TheTVDB does not list the others yet.')
            : match.series.inSonarr ? t('Specials are not requested here. Please switch the episodes on in Sonarr by hand.')
            : t('Specials are not requested here. Please add the series in Sonarr by hand and switch the episodes on there.'));
        return text.join(' ');
    }

    /** For a series Sonarr has under a title that could not be matched, or a special's own series after a wrong pick. */
    function linkRow(d, item, match) {
        if (match.special) {
            return el('div', { class: 'asLink' },
                el('p', { class: 'asMeta', text: t('Is this the right series? Save it, without changing anything in Sonarr.') }),
                saveButton(0));
        }
        var pick = el('select', { class: 'asInput', 'aria-label': t('Season') }, match.seasons.map(function (s) {
            return el('option', { value: s.number, selected: s.number === match.season, text: t('Season {0}', s.number) });
        }));
        return el('div', { class: 'asLink' },
            el('p', { class: 'asMeta', text: t('Already in Sonarr? Save which season this is, without changing anything there.') }),
            pick,
            saveButton());
        function saveButton(season) {
            return el('button', { type: 'button', class: 'asPlain', text: t('Only save the match'), onclick: function () {
                d.dialog.close();
                send(item, { aniListId: item.aniListId, tvdbId: match.series.tvdbId, seasons: [season === undefined ? Number(pick.value) : season], link: true }, 'Sonarr/Requests');
            } });
        }
    }

    function runFinish() {
        var d = openDialog(t('Check Finish'));
        d.body.appendChild(el('h2', { text: t('Check Finish') }));
        var status = el('p', { text: t('Checking AniList, Sonarr and Jellyfin …') });
        d.body.appendChild(status);
        api('POST', 'FinishRun').then(function (s) {
            status.textContent = t('{0} checked, {1} added, {2} removed, {3} not in Jellyfin yet.', s.checked, s.added, s.removed, s.skipped);
            d.body.appendChild(el('ul', { class: 'asNotes' }, s.notes.map(function (n) { return el('li', { text: tr(n) }); })));
        }).catch(function (err) {
            status.textContent = err.message;
        });
    }

    // ---------- Tab on the home page (same approach as the watchlist plugin) ----------

    function homeActive() {
        // Jellyfin may keep an old, hidden home page in the DOM next to the new one
        var page = document.querySelector('#indexPage:not(.hide)');
        if (!page) return null;
        var header = document.querySelector('.skinHeader');
        if (header && header.classList.contains('noHomeButtonHeader')) return page;
        return /^#\/home(\.html)?(\?|$)/.test(location.hash) ? page : null;
    }

    function ensureContent(page) {
        var existing = page.querySelector('.asTabContent');
        if (existing) return existing;
        var homeTab = page.querySelector('#homeTab') || page.querySelector('.tabContent');
        if (!homeTab || !homeTab.parentNode) return null;
        var content = el('div', { class: 'tabContent pageTabContent asTabContent', 'data-index': TAB });
        homeTab.parentNode.appendChild(content);
        return content;
    }

    function hideContent() {
        document.querySelectorAll('.asTabContent.is-active').forEach(function (own) { own.classList.remove('is-active'); });
    }

    function ensureTab() {
        var page = homeActive();
        var content = page && ensureContent(page);
        if (!content) return;

        // The watchlist took over: do not come back here after a details page
        if (!content.classList.contains('is-active') && page.querySelector('.wlTabContent.is-active')) session(SESSION_KEY, '0');

        var slider = document.querySelector('.skinHeader .headerTabs .emby-tabs-slider');
        if (!slider) return;
        var own = slider.querySelector('.asTabButton');
        if (content.classList.contains('is-active') && !(own && own.classList.contains('emby-tab-button-active'))) hideContent();
        if (own) {
            // Stay behind the watchlist, whichever script ran first
            var watchlist = slider.querySelector('.wlTabButton');
            if (watchlist && own.compareDocumentPosition(watchlist) & Node.DOCUMENT_POSITION_FOLLOWING) slider.appendChild(own);
            return;
        }
        var native = slider.querySelectorAll('.emby-tab-button:not(.asTabButton):not(.wlTabButton)');
        if (native.length < 2) return;

        var button = el('button', { type: 'button', class: 'emby-tab-button emby-button asTabButton', 'data-index': TAB }, el('div', { class: 'emby-button-foreground', text: t('Anime Season') }));
        // Themes like ElegantFin show icons in front of the tabs
        var before = getComputedStyle(native[0], '::before').content;
        if (before && before !== 'none' && before !== 'normal' && before !== '""') button.classList.add('asWithIcon');
        button.addEventListener('click', function (e) {
            e.stopPropagation();
            activate();
        });
        slider.appendChild(button);

        var tabs = slider.closest('[is="emby-tabs"], .emby-tabs');
        if (tabs && !tabs.__asHooked) {
            tabs.__asHooked = true;
            tabs.addEventListener('beforetabchange', function () {
                session(SESSION_KEY, '0');
                hideContent();
            });
        }

        // Back from a details page
        if (session(SESSION_KEY) === '1' && Date.now() - state.lastPopstate < 4000) activate();
    }

    function activate() {
        var page = homeActive();
        var content = page && page.querySelector('.asTabContent');
        if (!content) return;
        var button = document.querySelector('.asTabButton');
        if (button) {
            button.parentNode.querySelectorAll('.emby-tab-button-active').forEach(function (b) { b.classList.remove('emby-tab-button-active'); });
            button.classList.add('emby-tab-button-active');
        }
        content.parentNode.querySelectorAll('.tabContent').forEach(function (tab) { setClass(tab, 'is-active', tab === content); });
        session(SESSION_KEY, '1');
        session(WATCHLIST_SESSION_KEY, '0');
        render();
        load(false);
    }

    /** Light themes do not always define a paper color, so tell the stylesheet by the text color. */
    function updateThemeClass() {
        var rgb = /rgba?\((\d+),\s*(\d+),\s*(\d+)/.exec(getComputedStyle(document.body).color);
        if (rgb) setClass(document.documentElement, 'as-light', 0.299 * rgb[1] + 0.587 * rgb[2] + 0.114 * rgb[3] < 128);
    }

    // ---------- Link in the app bar (Modern layout) and in side menus ----------

    function tabParam() {
        return new URLSearchParams(location.hash.split('?')[1] || '').get('tab');
    }

    function hostOf(link) {
        var parent = link.parentElement;
        return parent && parent.tagName === 'LI' && parent.children.length === 1 ? parent : link;
    }

    function makeLink(favorite) {
        var clone = hostOf(favorite).cloneNode(true);
        var link = clone.tagName === 'A' ? clone : clone.querySelector('a');
        link.classList.add('asNavLink');
        link.setAttribute('href', favorite.getAttribute('href').replace(/tab=1$/, 'tab=' + TAB));
        link.removeAttribute('aria-current');
        link.removeAttribute('id');
        link.title = t('Anime Season');

        var path = link.querySelector('svg path');
        if (path) {
            path.setAttribute('d', ICON);
            path.closest('svg').querySelectorAll('path').forEach(function (p, i) { if (i > 0) p.remove(); });
        }
        var icon = link.querySelector('.material-icons');
        if (icon) {
            icon.classList.remove('favorite');
            icon.classList.add('event');
            icon.textContent = '';
        }

        var walker = document.createTreeWalker(link, NodeFilter.SHOW_TEXT);
        var done = false;
        while (walker.nextNode()) {
            var node = walker.currentNode;
            if (!node.nodeValue.trim() || node.parentElement.closest('svg, .material-icons')) continue;
            node.nodeValue = done ? '' : t('Anime Season');
            done = true;
        }

        link.addEventListener('click', function (e) {
            // The router ignores a link to the page it is already on
            if (homeActive() && tabParam() === TAB) {
                e.preventDefault();
                activate();
            }
            var backdrop = document.querySelector('.MuiDrawer-root .MuiBackdrop-root');
            if (backdrop) setTimeout(function () { backdrop.click(); }, 0);
        });
        return clone;
    }

    function ensureLinks() {
        document.querySelectorAll('a[href*="tab=1"]').forEach(function (favorite) {
            var href = favorite.getAttribute('href').replace(/^#/, '');
            if (!/(^|\/)home(\.html)?\?tab=1$/.test(href) || favorite.matches('.wlNavLink, .asNavLink')) return;
            var place = hostOf(favorite);
            var isLink = function (node, cls) { return !!node && (node.classList.contains(cls) || !!node.querySelector(':scope > .' + cls)); };
            // The watchlist insists on standing right behind "Favorites", so go behind it
            if (isLink(place.nextElementSibling, 'wlNavLink')) place = place.nextElementSibling;
            if (isLink(place.nextElementSibling, 'asNavLink')) return;
            Array.from(place.parentElement.children).forEach(function (old) { if (isLink(old, 'asNavLink')) old.remove(); });
            place.insertAdjacentElement('afterend', makeLink(favorite));
        });
        var active = !!visibleContent();
        document.querySelectorAll('.asNavLink').forEach(function (link) { setClass(link, 'asNavLink-active', active); });
    }

    // Open the tab when the URL says so, once per visit, so other tabs can still be chosen
    function openFromUrl() {
        var page = homeActive();
        if (!page || tabParam() !== TAB) {
            // Without a tab bar nothing else hides our content when the URL changes
            if (page && state.urlOpened && !document.querySelector('.asTabButton')) {
                hideContent();
                session(SESSION_KEY, '0');
            }
            state.urlOpened = null;
            return;
        }
        if (state.urlOpened === location.hash || !page.querySelector('.asTabContent')) return;
        state.urlOpened = location.hash;
        activate();
    }

    // ---------- Start ----------

    var timer = null;
    function schedule() {
        if (timer) return;
        timer = setTimeout(function () {
            timer = null;
            if (!ready()) return;
            var userId = client().getCurrentUserId();
            if (userId !== state.userId) {
                state.userId = userId;
                state.data = null;
                state.error = null;
                state.loading = null;
                state.busy = {};
                state.sent = {};
                if (visibleContent()) {
                    render();
                    load(true);
                }
            }
            updateThemeClass();
            ensureTab();
            openFromUrl();
            ensureLinks();
        }, 120);
    }

    window.addEventListener('popstate', function () { state.lastPopstate = Date.now(); });
    window.addEventListener('hashchange', schedule);

    function start() {
        new MutationObserver(schedule).observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['class'] });
        schedule();
    }

    if (document.body) start();
    else document.addEventListener('DOMContentLoaded', start);
})();
