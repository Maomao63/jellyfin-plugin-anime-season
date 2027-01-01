/* Texts of the Anime Season plugin. English is the base; German follows Jellyfin's display language.
   To add a language, add a table next to DE. A text without a translation stays English. */
(function () {
    'use strict';

    if (window.AnimeSeasonTexts) return;

    var DE = {
        'Anime Season': 'Anime-Season',
        // Cards and filters
        'All': 'Alle', 'Films': 'Filme', 'Shorts': 'Kurzfolgen', 'Short': 'Kurz', 'Music': 'Musik', 'Film': 'Film', 'Series': 'Serie', 'Season': 'Staffel', 'Title': 'Titel',
        'Airing': 'Läuft', 'Finished': 'Abgeschlossen', 'Not yet aired': 'Noch nicht gestartet', 'Cancelled': 'Abgebrochen', 'On hiatus': 'Pausiert',
        'Japanese': 'Japanisch', 'Episodes': 'Folgen', 'Score': 'Bewertung',
        '1 episode': '1 Folge', '{0} episodes': '{0} Folgen', '{0}/{1} ep.': '{0}/{1} Folgen', 'Series there': 'Serie da', 'Series not there': 'Serie nicht da', 'Film there': 'Film da', 'Film not there': 'Film nicht da', 'Not requested': 'Nicht angefragt', 'Not listed': 'Nicht gelistet', '{0} of {1} episodes': '{0} von {1} Folgen', 'episodes unknown': 'Folgen unbekannt',
        'Title, genre or studio': 'Titel, Genre oder Studio', 'Filter by title, genre or studio': 'Titel, Genre oder Studio filtern', 'only missing': 'nur fehlende',
        'Queue': 'Warteschlange', 'In the queue': 'In Warteschlange', 'Put in the queue': 'In Warteschlange', 'Reserve': 'Vormerken', 'Take out': 'Entfernen',
        'Check now': 'Jetzt prüfen', 'Checking now …': 'Prüfe jetzt …', 'waiting for TheTVDB': 'wartet auf TheTVDB', 'Needs you': 'Braucht dich', 'Look yourself': 'Selbst suchen',
        'since {0}': 'seit {0}', 'starts {0}': 'startet {0}', 'last checked {0}': 'zuletzt geprüft {0}', 'not checked yet': 'noch nicht geprüft',
        'Requested lately: {0}': 'Zuletzt angefragt: {0}', 'Nothing is waiting right now.': 'Gerade wartet nichts.',
        'Not on TheTVDB yet. Waiting for the entry there.': 'Noch nicht auf TheTVDB. Warte auf den Eintrag dort.',
        'Not on TheTVDB yet? Put it in the queue instead.': 'Noch nicht auf TheTVDB? Dann setz den Titel in die Warteschlange.',
        'The plugin looks every hour. As soon as TheTVDB lists the title for certain, it is requested in Sonarr by itself.': 'Das Plugin schaut jede Stunde nach. Sobald TheTVDB den Titel eindeutig führt, wird er automatisch in Sonarr angefragt.',
        'TheTVDB does not list this title yet. Put it in the queue: the plugin then looks every hour and requests it in Sonarr as soon as it is listed.': 'TheTVDB führt diesen Titel noch nicht. Setz ihn in die Warteschlange: Das Plugin schaut dann jede Stunde nach und fragt ihn in Sonarr an, sobald er gelistet ist.',
        'A check is already running.': 'Es läuft schon eine Prüfung.', 'This user may no longer request series in Sonarr.': 'Dieser Benutzer darf keine Serien mehr in Sonarr anfragen.',
        'In the queue.': 'In der Warteschlange.', 'Taken out of the queue.': 'Aus der Warteschlange genommen.', 'The queue was checked.': 'Die Warteschlange wurde geprüft.',
        'TheTVDB lists it by now. It is in Sonarr.': 'TheTVDB führt den Titel inzwischen. Er ist in Sonarr.', 'The queue is full.': 'Die Warteschlange ist voll.',
        'Somebody else queued this title.': 'Diesen Titel hat jemand anderes vorgemerkt.', 'AniList does not know this title any more.': 'AniList kennt diesen Titel nicht mehr.',
        'The queue could not be saved. Please try again.': 'Die Warteschlange konnte nicht gespeichert werden. Bitte noch einmal versuchen.',
        'The queue cannot be read. Please look at queue.json in the plugin\'s data folder.': 'Die Warteschlange ist nicht lesbar. Bitte die Datei queue.json im Datenordner des Plugins ansehen.',
        'TheTVDB lists this title under the specials of its series, which the plugin does not request.': 'TheTVDB führt diesen Titel unter den Specials der Serie. Die fragt das Plugin nicht an.',
        'TheTVDB lists the series, but it is not certain which season this title is. Please pick it yourself.': 'TheTVDB führt die Serie, aber es ist nicht sicher, welche Staffel dieser Titel ist. Bitte selbst auswählen.',
        'Your sign-in has run out. Please sign in to Jellyfin again.': 'Deine Anmeldung ist abgelaufen. Bitte melde dich in Jellyfin neu an.',
        'last': 'letzte', 'current': 'aktuell', 'next': 'nächste',
        'Loading the season …': 'Lade die Season …', 'Try again': 'Noch einmal versuchen', 'Not updated: {0}': 'Nicht aktualisiert: {0}',
        'No title matches this filter.': 'Kein Titel passt zu diesem Filter.', 'AniList lists no titles for this season yet.': 'AniList kennt für diese Season noch keine Titel.',
        'About {0}': 'Infos zu {0}', 'Close': 'Schließen',
        'Available': 'Vorhanden', 'In Sonarr': 'In Sonarr', 'Requested': 'Angefragt', 'Request': 'Anfragen', 'Search & request': 'Suchen & anfragen', 'Checking …': 'Wird geprüft …', 'Not listed yet': 'Noch nicht gelistet',
        'TheTVDB does not seem to list this yet. Click to reserve it or to look yourself.': 'TheTVDB scheint den Titel noch nicht zu führen. Klicken, um ihn vorzumerken oder selbst zu suchen.',
        'Requesting …': 'Wird angefragt …', 'Still working …': 'Arbeitet noch …',
        'Requests are not set up.': 'Anfragen sind nicht eingerichtet.',
        'Requests are not set up yet. Set up Sonarr or Seerr in the plugin settings.': 'Anfragen sind noch nicht eingerichtet. Richte in den Plugin-Einstellungen Sonarr oder Seerr ein.',
        // Dialogs
        'Pick a season': 'Staffel wählen', 'Loading the seasons …': 'Lade die Staffeln …', 'Season {0}': 'Staffel {0}',
        'TMDB does not list season {0} yet. Try again later or pick another season.': 'TMDB kennt Staffel {0} noch nicht. Bitte später noch einmal versuchen oder eine andere Staffel wählen.',
        'TMDB lists no season yet.': 'TMDB kennt noch keine Staffel.',
        'The season is not certain. Please check.': 'Die Staffel ist nicht sicher zugeordnet. Bitte kurz prüfen.',
        'available or requested': 'schon da oder angefragt', 'monitored': 'überwacht',
        'Search in Seerr': 'In Seerr suchen', 'Search TheTVDB': 'TheTVDB durchsuchen', 'Pick the right title': 'Passenden Titel wählen', 'Search': 'Suchen', 'Searching …': 'Suche …',
        'Nothing found. Try another title.': 'Nichts gefunden. Versuche einen anderen Titel.',
        'Request film': 'Film anfragen', 'Request this film?': 'Diesen Film anfragen?',
        'Asking Sonarr …': 'Frage Sonarr …', 'Open in Sonarr': 'In Sonarr öffnen', 'Wrong series? Search': 'Falsche Serie? Suchen', 'Only save the match': 'Nur zuordnen',
        'TheTVDB lists no season of this series yet. Please try again later.': 'TheTVDB führt noch keine Staffel dieser Serie. Bitte später noch einmal versuchen.',
        'TheTVDB does not seem to list this season yet. Please try again later.': 'TheTVDB scheint diese Staffel noch nicht zu führen. Bitte später noch einmal versuchen.',
        'TheTVDB does not seem to list this season yet. Only pick one if you want exactly that.': 'TheTVDB scheint diese Staffel noch nicht zu führen. Nur eine wählen, wenn du genau diese willst.',
        'TheTVDB does not list this season yet. Sonarr monitors new seasons of this series by itself. Nothing to do.': 'TheTVDB führt diese Staffel noch nicht. Sonarr überwacht neue Staffeln dieser Serie von selbst. Es ist nichts zu tun.',
        'TheTVDB does not list this season yet. Request it all the same: Sonarr then monitors new seasons of this series and takes it once it is listed.': 'TheTVDB führt diese Staffel noch nicht. Du kannst sie trotzdem anfragen: Sonarr überwacht dann neue Staffeln dieser Serie und übernimmt sie, sobald sie gelistet ist.',
        'It is not known which season this is. Please pick the right one.': 'Welche Staffel das ist, ist unbekannt. Bitte die passende wählen.',
        'This series is already in Sonarr. The picked season is switched on, and Sonarr will monitor new seasons by itself.': 'Diese Serie ist schon in Sonarr. Die gewählte Staffel wird eingeschaltet, und Sonarr überwacht neue Staffeln künftig von selbst.',
        'Already monitored in Sonarr: {0} of {1} episodes are there. Nothing to do.': 'Wird in Sonarr schon überwacht: {0} von {1} Folgen sind da. Es ist nichts zu tun.',
        'Already monitored in Sonarr. Nothing to do.': 'Wird in Sonarr schon überwacht. Es ist nichts zu tun.',
        'Already in Sonarr? Save which season this is, without changing anything there.': 'Schon in Sonarr? Speichere, welche Staffel das ist, ohne dort etwas zu ändern.',
        // Finish
        'Check Finish now': 'Finish jetzt prüfen', 'Check Finish': 'Finish prüfen', 'Checking AniList, Sonarr and Jellyfin …': 'Prüfe AniList, Sonarr und Jellyfin …',
        '{0} checked, {1} added, {2} removed, {3} not in Jellyfin yet.': '{0} geprüft, {1} neu, {2} herausgenommen, {3} noch nicht in Jellyfin.',
        // Connection
        'The server answered with error {0}.': 'Der Server antwortet mit Fehler {0}.', 'Jellyfin cannot be reached.': 'Jellyfin ist nicht erreichbar.',

        // Settings page
        'Show the "Anime Season" tab': 'Tab „Anime-Season“ anzeigen',
        'Sonarr and Radarr': 'Sonarr und Radarr',
        'They show what is already monitored. Sonarr can also take the requests for series, see below. Radarr is only read.': 'Sie zeigen, was schon überwacht wird. Sonarr kann auch die Anfragen für Serien annehmen, siehe unten. Radarr wird nur gelesen.',
        'Address of Sonarr': 'Adresse von Sonarr', 'API key of Sonarr': 'API-Schlüssel von Sonarr', 'Address of Radarr': 'Adresse von Radarr', 'API key of Radarr': 'API-Schlüssel von Radarr',
        'Delete the saved key': 'Gespeicherten Schlüssel löschen',
        'A key is saved. Leave this empty to keep it.': 'Ein Schlüssel ist gespeichert. Leer lassen, um ihn zu behalten.', 'No key saved yet.': 'Noch kein Schlüssel gespeichert.',
        'Request series in Sonarr': 'Serien in Sonarr anfragen',
        'Series go straight to Sonarr, with the seasons and episodes of TheTVDB. Only administrators and the users chosen here can do this, without any approval. Everyone else keeps requesting series in Seerr.': 'Serien gehen direkt an Sonarr, mit den Staffeln und Folgen von TheTVDB. Das können nur Administratoren und die hier gewählten Benutzer, ohne Genehmigung. Alle anderen fragen Serien weiter in Seerr an.',
        'Quality profile for new series': 'Qualitätsprofil für neue Serien', 'Root folder for new series': 'Stammordner für neue Serien',
        'Search for the episodes at once': 'Sofort nach den Folgen suchen', 'Who else may request in Sonarr?': 'Wer darf außerdem in Sonarr anfragen?', 'Administrators always can.': 'Administratoren können es immer.',
        'No other users.': 'Keine weiteren Benutzer.',
        'Save the address and key first; the choices from Sonarr appear then.': 'Zuerst Adresse und Schlüssel speichern, dann erscheint hier die Auswahl aus Sonarr.',
        'Save the address and key first; the targets from Seerr appear then.': 'Zuerst Adresse und Schlüssel speichern, dann erscheinen hier die Ziele aus Seerr.',
        'Loading from Sonarr …': 'Wird aus Sonarr geladen …', 'Loading from Seerr …': 'Wird aus Seerr geladen …',
        'Requests in Sonarr start once a profile and a folder are saved.': 'Anfragen in Sonarr gehen, sobald Profil und Ordner gespeichert sind.',
        'Takes requests for films, and for series of users who may not request in Sonarr. It is only asked when somebody requests a title, always with that person\'s Seerr account.': 'Nimmt Anfragen für Filme an, und für Serien von Benutzern, die nicht in Sonarr anfragen dürfen. Seerr wird nur gefragt, wenn jemand einen Titel anfragt, immer mit dem Seerr-Konto dieser Person.',
        'Address': 'Adresse', 'API key': 'API-Schlüssel', 'Target for series': 'Ziel für Serien', 'Target for films': 'Ziel für Filme',
        'Please choose': 'Bitte wählen', 'Saved: {0}': 'Gespeichert: {0}', 'Suggested by name. It applies once you save.': 'Vorschlag nach dem Namen. Er gilt erst nach dem Speichern.',
        'Adds finished anime to the watchlist every six hours, for example under "Fall 2026-Finish". Needs Sonarr and the Watchlist plugin 1.7.0 or newer.': 'Trägt fertige Anime alle sechs Stunden in die Merkliste ein, zum Beispiel unter „Herbst 2026-Finish“. Braucht Sonarr und das Plugin Watchlist ab 1.7.0.',
        'Switch Season-Finish on': 'Season-Finish einschalten', 'Who gets the category?': 'Wer bekommt die Kategorie?',
        'Save': 'Speichern', 'Saving …': 'Speichere …', 'Saved.': 'Gespeichert.',

        // Messages from the server
        'The request is incomplete.': 'Die Anfrage ist unvollständig.',
        'Seerr is not set up.': 'Seerr ist nicht eingerichtet.',
        'Seerr did not answer in time. Please check in Seerr whether the request arrived.': 'Seerr hat nicht rechtzeitig geantwortet. Bitte in Seerr prüfen, ob die Anfrage angekommen ist.',
        'This season is already requested or available.': 'Diese Staffel ist schon angefragt oder vorhanden.',
        'This title is already requested.': 'Dieser Titel ist schon angefragt.',
        'You have reached your request limit in Seerr.': 'Dein Seerr-Kontingent ist aufgebraucht.',
        'This title is blocked in Seerr.': 'Dieser Titel ist in Seerr gesperrt.',
        'Your Seerr account may not request this.': 'Dein Seerr-Konto darf das nicht anfragen.',
        'Requested, waiting for approval in Seerr.': 'Angefragt, wartet auf Freigabe in Seerr.', 'Requested.': 'Angefragt.',
        'No Seerr account is linked to your Jellyfin account.': 'Kein Seerr-Konto mit deinem Jellyfin-Konto verknüpft.',
        'The target for requests is not set or missing in Seerr. Please check the plugin settings.': 'Das Ziel für Anfragen ist nicht eingestellt oder fehlt in Seerr. Bitte die Plugin-Einstellungen prüfen.',
        'The anime target could not be set, so the request was withdrawn. Please try again later.': 'Das Anime-Ziel ließ sich nicht eintragen, die Anfrage wurde zurückgezogen. Bitte später noch einmal versuchen.',
        'Titles you have are not recognised, so requests are blocked.': 'Vorhandene Titel werden nicht erkannt, Anfragen sind gesperrt.',
        'The Jellyfin library could not be read.': 'Die Jellyfin-Bibliothek ließ sich nicht lesen.',
        'AniList answered only in part. Sequels you have may not be marked.': 'AniList antwortet nur teilweise. Bei Fortsetzungen kann „Vorhanden“ fehlen.',
        'Season-Finish needs the address and API key of Sonarr.': 'Season-Finish braucht Adresse und API-Schlüssel von Sonarr.',
        'The anime mapping list cannot be reached right now.': 'Die Anime-Zuordnungsliste ist gerade nicht erreichbar.',
        'The anime mapping list cannot be reached.': 'Die Anime-Zuordnungsliste ist nicht erreichbar.', 'The anime mapping list is empty.': 'Die Anime-Zuordnungsliste ist leer.',
        'Seerr sent an empty answer.': 'Seerr hat eine leere Antwort geschickt.', 'The answer from Seerr cannot be read.': 'Die Antwort von Seerr ist nicht lesbar.', 'Seerr does not answer.': 'Seerr antwortet nicht.',
        'The address of Seerr is not valid.': 'Die Seerr-Adresse ist ungültig.', 'Seerr cannot be reached.': 'Seerr ist nicht erreichbar.',
        'A Jellyfin user in the settings no longer exists.': 'Ein eingestellter Jellyfin-Benutzer existiert nicht mehr.',
        'The Watchlist plugin is missing or older than 1.7.0.': 'Die Merkliste (Watchlist) fehlt oder ist älter als 1.7.0.', 'The Watchlist plugin does not answer.': 'Die Merkliste antwortet nicht.', 'The Watchlist plugin sent an empty answer.': 'Die Merkliste hat leer geantwortet.',
        'AniList cannot be reached right now.': 'AniList ist gerade nicht erreichbar.', 'AniList cannot be reached.': 'AniList ist nicht erreichbar.', 'AniList sent an empty answer.': 'AniList hat eine leere Antwort geschickt.',
        'A check is already running.': 'Prüfung läuft schon.', 'Season-Finish is switched off.': 'Season-Finish ist ausgeschaltet.', 'No user is chosen for Season-Finish.': 'Für Season-Finish ist kein Empfänger ausgewählt.',
        'Sonarr reports no series (wrong address?).': 'Sonarr meldet keine Serien (falsche Adresse?).', 'Jellyfin finds none of the known anime (library offline?).': 'Jellyfin findet keinen einzigen der bekannten Anime (Bibliothek nicht erreichbar?).',
        'The plugin\'s file finish.json cannot be read.': 'Die Datei finish.json des Plugins ist nicht lesbar.',
        'Jellyfin shows none of the series right now, so the entries stay.': 'Jellyfin zeigt gerade keine der Serien, die Einträge bleiben stehen.', 'Jellyfin shows none of the films right now, so the entries stay.': 'Jellyfin zeigt gerade keinen der Filme, die Einträge bleiben stehen.',
        'You already have a category with this name; it is left alone.': 'Du hast schon eine eigene Kategorie mit diesem Namen, sie bleibt unberührt.', 'The category was deleted and is not created again.': 'Kategorie wurde gelöscht und wird nicht neu angelegt.',
        'Requests through Sonarr are not set up.': 'Anfragen über Sonarr sind nicht eingerichtet.',
        'This title is no longer on the page. Please reload it.': 'Dieser Titel steht nicht mehr auf der Seite. Bitte neu laden.',
        'TheTVDB does not list this series any more.': 'TheTVDB führt diese Serie nicht mehr.',
        'TheTVDB does not list this season yet, so nothing was requested.': 'TheTVDB führt diese Staffel noch nicht, deshalb wurde nichts angefragt.',
        'This is already monitored in Sonarr. Nothing was changed.': 'Das wird in Sonarr schon überwacht. Es wurde nichts geändert.',
        'This is a special, which Sonarr keeps outside the regular seasons. Please switch it on in Sonarr by hand.': 'Das ist ein Special, das Sonarr außerhalb der normalen Staffeln führt. Bitte von Hand in Sonarr einschalten.',
        'TheTVDB lists this under the specials of its series. Click for details.': 'TheTVDB führt das unter den Specials der Serie. Klicken für Details.',
        'This is a special.': 'Das ist ein Special.', 'Nothing to do.': 'Es ist nichts zu tun.', 'What is missing is monitored. Nothing to do.': 'Was fehlt, wird überwacht. Es ist nichts zu tun.',
        'In Sonarr these are episodes {0} to {1} of the specials; {2} of {3} are there.': 'In Sonarr sind das die Folgen {0} bis {1} der Specials, {2} von {3} sind da.',
        'In Sonarr this is episode {0} of the specials; {1} of {2} is there.': 'In Sonarr ist das Folge {0} der Specials, {1} von {2} ist da.',
        'Its first episode is there. How many there will be is not known yet.': 'Die erste Folge ist da. Wie viele es werden, steht noch nicht fest.',
        'TheTVDB does not list the others yet.': 'Die übrigen führt TheTVDB noch nicht.',
        'Specials are not requested here. Please switch the episodes on in Sonarr by hand.': 'Specials werden hier nicht angefragt. Bitte die Folgen von Hand in Sonarr einschalten.',
        'Specials are not requested here. Please add the series in Sonarr by hand and switch the episodes on there.': 'Specials werden hier nicht angefragt. Bitte die Serie von Hand in Sonarr anlegen und die Folgen dort einschalten.',
        'Is this the right series? Save it, without changing anything in Sonarr.': 'Ist das die richtige Serie? Speichere sie, ohne in Sonarr etwas zu ändern.',
        'Match saved.': 'Zuordnung gespeichert.', 'Added to Sonarr.': 'In Sonarr angelegt.', 'New seasons are now monitored in Sonarr.': 'Neue Staffeln werden jetzt in Sonarr überwacht.', 'Season switched on in Sonarr.': 'Staffel in Sonarr eingeschaltet.',
        'The season is monitored, but Sonarr did not start the search. Please start it there.': 'Die Staffel wird überwacht, aber Sonarr hat die Suche nicht gestartet. Bitte dort starten.'
    };

    // Messages with a changing part
    var DE_PATTERNS = [
        [/^The address of (\w+) is not valid\.$/, 'Die {1}-Adresse ist ungültig.'],
        [/^The address of (\w+) must start with http:\/\/ or https:\/\/\.$/, 'Die Adresse von {1} muss mit http:// oder https:// beginnen.'],
        [/^The anime mapping list answered with error (\d+)\.$/, 'Die Anime-Zuordnungsliste antwortet mit Fehler {1}.'],
        [/^(\w+) answered with error (\d+)\.( \(.*\))?$/, '{1} antwortet mit Fehler {2}.{3}'],
        [/^(\w+) cannot be reached\.$/, '{1} ist nicht erreichbar.'],
        [/^(\w+) is not set up in the plugin settings yet\.$/, '{1} ist in den Plugin-Einstellungen noch nicht eingetragen.'],
        [/^Requested series are therefore not marked\.$/, 'Bei Serien fehlt deshalb „Angefragt“.'],
        [/^Requested films are therefore not marked\.$/, 'Bei Filmen fehlt deshalb „Angefragt“.'],
        [/^The anime target could not be set and request (\d+) could not be withdrawn\. Please check in Seerr\.$/, 'Das Anime-Ziel ließ sich nicht eintragen und die Anfrage Nr. {1} nicht zurückziehen. Bitte in Seerr prüfen.'],
        [/^AniList reports an error: (.*)$/, 'AniList meldet einen Fehler: {1}'],
        [/^The Watchlist plugin reports an error: (.*)$/, 'Die Merkliste meldet einen Fehler: {1}'],
        [/^Season (\d+)$/, 'Staffel {1}'],
        [/^Spring (\d+)$/, 'Frühling {1}'], [/^Summer (\d+)$/, 'Sommer {1}'], [/^Fall (\d+)$/, 'Herbst {1}'],
        // Finish notes: "<title>: <what happened>"
        [/^(.*): complete in Sonarr, Jellyfin shows (\d+) of (\d+) episodes$/, '{1}: in Sonarr fertig, Jellyfin zeigt {2} von {3} Folgen'],
        [/^(.*): removed \(Sonarr knows (\d+) of (\d+) episodes\)$/, '{1}: herausgenommen (Sonarr kennt {2} von {3} Folgen)'],
        [/^(.*): removed \((\d+) of (\d+) episodes\)$/, '{1}: herausgenommen ({2} von {3} Folgen)'],
        [/^(.*): removed \(no longer complete in Jellyfin\)$/, '{1}: herausgenommen (nicht mehr vollständig in Jellyfin)'],
        [/^(.*): removed \((.*)\)$/, '{1}: herausgenommen ({2})'],
        [/^(.*): (You already have a category with this name; it is left alone\.)$/, '{1}: Du hast schon eine eigene Kategorie mit diesem Namen, sie bleibt unberührt.'],
        [/^(.*): (The category was deleted and is not created again\.)$/, '{1}: Kategorie wurde gelöscht und wird nicht neu angelegt.']
    ];

    // Jellyfin sets <html lang> to the user's display language
    function lang() {
        return document.documentElement.getAttribute('lang') || navigator.language || 'en';
    }

    function german() {
        return /^de\b/i.test(lang());
    }

    /** Translates a text of the page; {0}, {1} … are filled in. */
    function t(text) {
        var values = arguments;
        var found = german() && Object.prototype.hasOwnProperty.call(DE, text) ? DE[text] : text;
        return found.replace(/\{(\d)\}/g, function (_, i) { return String(values[Number(i) + 1]); });
    }

    /** Translates a finished message of the server, sentence by sentence if need be. */
    function tr(message) {
        if (!german() || !message) return message;
        if (Object.prototype.hasOwnProperty.call(DE, message)) return DE[message];
        var season = /^((?:Winter|Spring|Summer|Fall) \d+): (.*)$/.exec(message); // "<season>: <what went wrong>"
        if (season) return tr(season[1]) + ': ' + tr(season[2]);
        for (var i = 0; i < DE_PATTERNS.length; i++) {
            var hit = DE_PATTERNS[i][0].exec(message);
            if (hit) return DE_PATTERNS[i][1].replace(/\{(\d)\}/g, function (_, n) { return hit[n] || ''; });
        }
        var cut = message.search(/[.!?)] [A-Z]/);
        return cut > 0 ? tr(message.slice(0, cut + 1)) + ' ' + tr(message.slice(cut + 2)) : message;
    }

    window.AnimeSeasonTexts = { lang: lang, t: t, tr: tr };
})();
