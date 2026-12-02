# Narrimo

Musik- und Hörbuch-Player für Android (später auch iOS), gebaut mit .NET MAUI.

- lokale Musik abspielen
- Subsonic-Server (Navidrome, Airsonic, Gonic …): streamen und herunterladen
- Songtexte im Player, synchronisiert mitlaufend oder als Text: aus der Datei (MP3, FLAC, Ogg, M4A) oder vom Subsonic-Server, für Downloads auch offline
- Hörbücher mit gespeichertem Fortschritt
- Playlisten aus lokalen und Subsonic-Titeln mit Cover (zufälliges Album-Mosaik oder aus dem Namen berechnetes Titelbild): anlegen, umsortieren, teilen, als M3U8 exportieren/importieren und alle zusammen als ZIP sichern
- Jahresrückblick: meistgehörte Titel, Künstler, Alben und Genres, Hörverlauf, Rekorde und Neuentdeckungen
- Deutsch und Englisch (in den Einstellungen wählbar, sonst wie das System)

## Aufbau

| Projekt | Inhalt |
|---|---|
| `Bard.Core` | Plattformunabhängig: Modelle, `IPlayer`, Subsonic-Client, Hörbuch-Fortschritt, Playlisten (SQLite) und M3U8 |
| `Bard.App` | MAUI-App: UI, ViewModels; `Platforms/Android/Playback` enthält den Media3-Player; Texte in `Resources/Strings/AppResources.resx` (Englisch) und `AppResources.de.resx` |
| `Bard.Core.Tests` | xUnit-Tests für `Bard.Core` |

## Bauen & Starten

```bash
dotnet test Bard.Core.Tests                         # Tests
dotnet build Bard.App -f net10.0-android            # bauen
dotnet build Bard.App -f net10.0-android -t:Run     # auf Gerät/Emulator installieren und starten
```

iOS kann nur auf einem Mac gebaut werden; dafür fehlt noch eine `IPlayer`-Implementierung mit AVPlayer.

## Secret-Scan

Die CI prüft bei jedem Push und Pull Request die komplette Git-Historie mit [Betterleaks](https://github.com/betterleaks/betterleaks) auf eingecheckte Keys und Passwörter. Findet sie etwas, schlägt der Build fehl.

Lokal (Betterleaks muss im `PATH` liegen):

```bash
git config core.hooksPath .githooks                        # Pre-commit-Hook aktivieren: prüft gestagte Änderungen
betterleaks git . --log-opts="--all" --redact -v           # ganze Historie prüfen, wie in der CI
```

Fehlalarme lassen sich mit einem `betterleaks:allow`-Kommentar in der Zeile oder über den Fingerprint in `.betterleaksignore` unterdrücken. Ist wirklich ein Secret im Repo gelandet, muss es widerrufen werden. Es nur aus der Historie zu entfernen reicht nicht.

## Release

Ein Tag `v<Version>` (passend zu `ApplicationDisplayVersion` in `Bard.App.csproj`, z. B. `v1.0`) startet den Release-Workflow: Er baut eine signierte APK und hängt sie an ein GitHub-Release. Dafür braucht das Repo die Secrets `NARRIMO_KEYSTORE_BASE64` und `NARRIMO_KEYSTORE_PASS`. Vor jedem Release `ApplicationVersion` erhöhen und den [Testplan](docs/testplan.md) auf einem Gerät mit der Release-APK durchgehen (mit Claude Code: `/release-test`). Die Testberichte bleiben lokal in `docs/release-tests/` und kommen nicht ins Repo.

Lokal signiert ein Release-Build nur, wenn `NARRIMO_KEYSTORE` (Pfad zum Keystore) und `NARRIMO_KEYSTORE_PASS` gesetzt sind, sonst mit dem Debug-Keystore. Der Keystore gehört nie ins Repo.

## Lizenz

Narrimo steht unter der [GNU General Public License v3.0](LICENSE).
