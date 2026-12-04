# RFG Team Hub – GitHub Pages

Diese Website ist eine **öffentliche statische Vorschau** für den RFG Team Hub.

## Veröffentlichung

Der Inhalt liegt in `docs/`. In GitHub unter **Settings → Pages** kann als Quelle `Deploy from a branch`, Branch `main`, Ordner `/docs` gewählt werden.

## Wichtiger Sicherheitshinweis

GitHub Pages kann kein Node.js/PHP ausführen und schützt keine vertraulichen Teamdaten. Diese Vorschau enthält deshalb absichtlich **keine echte Anmeldung** und fragt keine Passwörter ab.

Der Account-Server unter `node1.waifly.com:25433` ist derzeit nur über HTTP bestätigt. Eine HTTPS-GitHub-Pages-Seite kann diesen HTTP-Endpunkt nicht sicher direkt aufrufen (Mixed Content). Für den echten RFG-Login wird ein HTTPS-fähiger Backend-Endpunkt mit passender CORS-Konfiguration benötigt. Bis dahin niemals RFG-Passwörter in diese statische Seite eingeben.

Die bestehende Launcher-Website im Repository-Root wird durch diese Dateien nicht überschrieben.
