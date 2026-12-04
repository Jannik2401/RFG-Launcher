# RFG Team Website – erste Integrationsstufe

Diese PHP-Website verwendet dieselben Zugangsdaten wie der RFG-Launcher. Sie liest **nicht** direkt aus `users.json`. Die Anmeldung wird serverseitig an den bestehenden Account-Server weitergegeben.

## Dateien
- `login.php`: Login über `POST /api/login`
- `dashboard.php`: geschützte Beispiel-Startseite
- `includes/`: API-Aufruf, PHP-Session und Authentifizierung
- `assets/style.css`: responsives Grunddesign

## Hosting
Voraussetzungen: PHP 8+, PHP-cURL und HTTPS.

Auf dem PHP-Webhosting muss die Umgebungsvariable `RFG_API_BASE_URL` auf die HTTPS-Basisadresse deines Node-Account-Servers zeigen, inklusive Port falls nötig, aber ohne abschließenden API-Pfad. Beispiel: `https://accounts.example.de:25433`.

Die PHP-Dateien müssen über einen PHP-fähigen Webserver ausgeliefert werden. GitHub ist hier nur der Quellcode-Speicher; GitHub Pages führt PHP nicht aus.

## Wichtige Hinweise
- Aktuell wird der bestehende `/api/login`-Endpunkt verwendet. Die PHP-Sitzung wird serverseitig gehalten und der Kontostatus bei jedem Seitenaufruf über `/api/user-status` erneut geprüft.
- Der bestehende Account-Server verwendet SHA-256 mit Salt. Das ist nicht der empfohlene Standard für Passwortspeicherung; mittelfristig sollte auf Argon2id oder scrypt migriert werden.
- Die vorhandenen Account-Endpunkte `/api/user-status` und `/api/update-display-name` benötigen zusätzliche Zugriffskontrollen. Die Website verwendet den Status-Endpunkt nur zur Prüfung, gibt aber keine Passwörter oder Hashes an den Browser weiter.
- Vor öffentlichem Betrieb sollte der Account-Server zusätzlich gegen Login-Bruteforce geschützt und die Admin-API von einfachen Passwort-Headern auf serverseitige Sitzungen bzw. kurzlebige Tokens umgestellt werden.
