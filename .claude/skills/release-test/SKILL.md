---
name: release-test
description: Vor einem Release von Narrimo den kompletten Testplan (docs/testplan.md) auf dem angeschlossenen Android-Gerät gegen die Release-APK durchgehen, gefundene Bugs beheben und einen Testbericht schreiben. Verwenden bei "Release testen", "Release vorbereiten", "/release-test" oder vor dem Setzen eines v*-Tags.
---

# Release-Test

Ziel: Kein Release, bevor jeder P1-Fall im [Testplan](../../../docs/testplan.md) auf dem echten Gerät mit der
**Release-APK** grün ist. Gefundene Bugs werden behoben, nicht nur gemeldet.

Hilfsskript (PowerShell): `.claude/skills/release-test/ui.ps1` (`dump`, `tap`, `wait`, `shot`, `logmark`, `crashes`, `alive`, …).
Wie man das Gerät anspricht (JDK-Pfad, Display-ID, `run-as`) steht in der Memory `android-build-and-device`.

## Grundregeln

- **Daten des Nutzers sind tabu.** Nur Testobjekte mit dem Präfix `ZZ Test` anlegen, ändern oder löschen. Nur das
  Testalbum beschreiben. Nie deinstallieren, nie `pm clear`. Nichts aus der Bibliothek auf den PC kopieren.
- **Nicht committen, taggen oder pushen** ohne ausdrückliche Bestätigung (direkt auf `main`, keine Branches).
- **Lange Builds ankündigen:** Der Release-Build dauert mehrere Minuten. Vorher die Dauer nennen, im Hintergrund laufen
  lassen und Fortschritt melden.
- **M-Fälle** (Mensch nötig) sammeln und am Ende in **einer** Rückfrage an den Nutzer bündeln. Sie nicht einzeln
  zwischendurch abfragen. Ausnahme: Ein M-Schritt blockiert einen A-Fall, zum Beispiel ein Android-Erlaubnisdialog.
- Bei jedem Fall: vorher `ui.ps1 logmark`, nachher `ui.ps1 crashes` und `ui.ps1 alive`. Bei sichtbaren Prüfungen
  einen Screenshot machen (`ui.ps1 shot <ID>`) und ihn ansehen. Elemente nur über `dump`/`tap` per Text finden,
  nicht über geratene Koordinaten.

## Ablauf

### 1. Vorbereitung
0. **Ist die Release-APK wirklich auf dem Gerät?** Das ist der erste Schritt, vor allem anderen. Getestet wird nur,
   wenn alle drei Punkte stimmen:
   ```powershell
   ./ui.ps1 apkcheck <Pfad zur Release-APK>   # Standard: Bard.App/bin/Release/net11.0-android/de.brosef.narrimo-Signed.apk
   ```
   - Die SHA-256 der installierten `base.apk` ist gleich der lokalen Release-APK. Damit ist genau dieser Build drauf.
   - Das Paket ist **nicht** `DEBUGGABLE`.
   - `versionName`/`versionCode` passen zu `ApplicationDisplayVersion`/`ApplicationVersion` in `Bard.App.csproj`.

   Die lokale APK muss neuer sein als der letzte Commit, der Code ändert (`git log -1 --format=%ci -- Bard.App Bard.Core`).
   Sonst ist sie veraltet. Schlägt etwas fehl, geht es weiter mit Schritt 2 (bauen und installieren), danach wird
   `apkcheck` wiederholt. **Ohne grünen `apkcheck` startet kein Testfall.** Auch nach jeder Neuinstallation
   im Lauf (Bugfix-Runde) muss `apkcheck` wieder grün sein.
1. Abschnitt 0 des Testplans (R-01 … R-06) prüfen. Bei einem Fehlschlag bei R-01 bis R-04 stoppen und Bescheid
   geben. Eine fehlende Versionserhöhung oder fehlende Changelogs darf der Agent nach Rückfrage selbst ergänzen.
2. **Subsonic-Server prüfen**, bevor irgendetwas gebaut oder getestet wird: App öffnen, den Tab „Subsonic“ antippen und
   `ui.ps1 dump` ausführen. Steht dort „Noch kein Subsonic-Server eingerichtet.“ oder „Server einrichten“, oder kommt
   keine Künstlerliste, dann **stoppen** und dem Entwickler schreiben:
   > Bitte richte in Narrimo einen Subsonic-Server ein (Einstellungen → Subsonic-Server, bis „Verbunden ✓“ erscheint).
   > Ohne Server können die Subsonic-Tests (SU-01 … SU-07, PL-02, PL-03) nicht laufen. Antworte mit **go**, sobald er eingerichtet ist.

   Erst nach **„go“** weitermachen und den Tab noch einmal prüfen. Ist immer noch kein Server da, erneut nachfragen.
   Niemals selbst Zugangsdaten eingeben oder erfragen. Nach der Installation der Release-APK (Schritt 2) noch einmal
   prüfen, ob der Server weiter verbunden ist.
3. Prüfen, ob das Testalbum `Music/ZZ Test Album/` vorhanden ist (`adb shell ls`). Falls nicht, beim Nutzer nachfragen
   (siehe Testplan, Voraussetzungen).
4. **Datenbank sichern**, solange der installierte Build noch debuggable ist:
   `adb exec-out run-as de.brosef.narrimo cat files/bard.db > %USERPROFILE%\bard-db-backup\bard-<datum>.db`.
   Ist der installierte Build nicht debuggable, darauf hinweisen und fragen, ob ohne Sicherung weitergemacht wird.
5. Zählen, was den Nutzer betrifft, um es am Ende zu vergleichen: Anzahl der Playlisten und Anzahl der Downloads,
   per Screenshot oder Dump.

### 2. Release-APK bauen und installieren
```powershell
dotnet publish Bard.App/Bard.App.csproj -c Release -f net11.0-android -p:AndroidPackageFormat=apk `
  -p:JavaSdkDirectory=$env:LOCALAPPDATA\Android\jdk -p:AndroidSdkDirectory=$env:LOCALAPPDATA\Android\Sdk -o <scratchpad>\dist
adb install -r <scratchpad>\dist\de.brosef.narrimo-Signed.apk
```
Ohne `NARRIMO_KEYSTORE` signiert der Build mit dem Debug-Schlüssel und passt damit zur installierten Debug-App.
Meldet `adb install` den Fehler `INSTALL_FAILED_UPDATE_INCOMPATIBLE`: **stoppen und fragen.** Nicht deinstallieren.

### 3. Testplan durchgehen
- Zuerst `ui.ps1 apkcheck`, siehe Schritt 0. Ist es nicht grün, nicht testen.
- Die Abschnitte 1 bis 10 der Reihe nach abarbeiten. Für jeden Fall das Ergebnis notieren: ✅ / ❌ / ⏭ (übersprungen,
  mit Grund) / 🙋 (wartet auf den Menschen).
- Die Screenshots kritisch prüfen: abgeschnittene Texte, falsche Cover, überlappende Elemente, falsche Farben im
  hellen und dunklen Design und gemischte Sprachen.
- adb läuft über WLAN (Wireless Debugging): Nie Flugmodus oder WLAN aus, sonst reißt die Verbindung ab. Offline-Tests nur per App-Netzsperre (siehe SU-05).
- Am Ende alle `ZZ Test`-Objekte aufräumen, die App-Netzsperre aufheben, die Drehung zurücksetzen und die Zählung aus
  1.5 vergleichen.

### 4. Bugs beheben
Für jeden ❌:
1. Den Fehler eindeutig reproduzieren und den Logcat-Auszug sichern.
2. Die Ursache im Code suchen. Liegt die Logik in `Bard.Core`, **zuerst einen fehlschlagenden Unit-Test** in
   `Bard.Core.Tests` schreiben, dann beheben.
3. Ist der Fix klein und eindeutig, direkt beheben. Ist er groß, riskant oder eine Produktentscheidung (Verhalten
   ändern, Funktion streichen), nicht selbst entscheiden: Bug, Ursache und Vorschlag in den Bericht schreiben und
   den Nutzer fragen.
4. Wenn die Fixes gesammelt sind: `dotnet test`, Release neu bauen und installieren. Danach den betroffenen Fall,
   seinen ganzen Abschnitt und alle P1-Fälle aus Abschnitt 1 und 3 noch einmal laufen lassen (Regressions-Check).
5. Fiel der Bug nur auf dem Gerät auf, kommt ein neuer Testfall in `docs/testplan.md`, falls keiner ihn abdeckt.

### 5. Abschluss
1. Bericht nach `docs/release-tests/v<ApplicationDisplayVersion>.md` schreiben. **Nur lokal, nie committen** (der Ordner steht in `.gitignore`):
   - Datum, Commit, Gerät und Android-Version, Startzeit (S-02)
   - Tabelle aller Fälle mit Ergebnis
   - Gefundene Bugs: Symptom, Ursache, Fix (Datei), Test
   - Offene Punkte und akzeptierte Risiken
2. Die gebündelten 🙋-Fälle beim Nutzer abfragen und das Ergebnis in den Bericht eintragen.
3. Urteil: **Release freigegeben** nur, wenn alle P1-Fälle ✅ sind und jeder P2-❌ behoben oder vom Nutzer
   akzeptiert ist.
4. Dem Nutzer die Commits vorschlagen: Fixes einzeln mit deutscher Commit-Message wie im Repo üblich, dazu
   Testplan-Änderungen (den Bericht nicht). Danach den Tag `v<Version>`. Erst nach Bestätigung ausführen.
5. Hinweis: Auf dem Gerät läuft jetzt der Release-Build. Ohne `run-as`. Soll wieder der Debug-Build drauf, reicht
   ein normales Deploy, weil die Signatur gleich ist.

## Praxis-Hinweise (aus dem ersten Lauf, 02.12.2026)

- **Toasts** (Rückmeldungen wie „hinzugefügt“, „Wiederhergestellt …“) sieht `uiautomator` nicht, und sie sind nach 2–3 s
  weg: `ui.ps1 taptoast "<Knopf>" <ID>` tippt und macht nach 1 s einen Screenshot.
- **Player-Seite**: Solange sie spielt, scheitert `dump` („could not get idle state“), weil der Fortschritt ständig
  neu zeichnet. Kurz pausieren (`input keyevent KEYCODE_MEDIA_PAUSE`), dann klappt `dump`, und die Knöpfe heißen
  „Zurück“, „Weiter“, „Abspielen oder pausieren“, „Songtext“, „Warteschlange“, „Player schließen“.
  Zustand und Titel prüft man am zuverlässigsten mit `adb shell dumpsys media_session` (state=, description=).
- **Layout verschiebt sich**: Beim letzten Titel einer Warteschlange fehlt im Player die Leiste „Als Nächstes“, alles
  rutscht ~70 px nach unten. Koordinaten deshalb vor jedem Tippen neu aus `dump`/Screenshot holen.
- **Tastatur (SwiftKey)** ändert am Feldanfang die Groß-/Kleinschreibung („ZZ Test“ → „Z Test“/„zz Test“). Testnamen
  ohne Rücksicht auf Groß-/Kleinschreibung vergleichen; Tippen und Kürzen per `KEYCODE_DEL` funktioniert.
- **Zurück** auf einer Tab-Wurzelseite beendet die App (Startbildschirm). Danach `am start -n de.brosef.narrimo/…MainActivity`.
- **Subsonic-Tab** merkt sich seinen Navigationsstapel; vor Tests auf die Künstlerliste zurück.
- **`am kill`** wirkt nicht, solange der Mediendienst läuft (Prozess ist geschützt); das ist kein Fehler.
- **Signatur**: Auf dem Gerät läuft evtl. eine mit dem Release-Schlüssel signierte App (z. B. nach einem Lauf mit
  `NARRIMO_KEYSTORE`). Dann den Release-Build ebenfalls mit dem Keystore bauen, sonst lässt er sich nicht darüber
  installieren. Deinstallieren nur nach Rückfrage und nur nach einer App-Datensicherung (Einstellungen → Sichern).
  Achtung: Einstellungen (Design, Sprache, „Singles einsortieren“, Subsonic-Login, Ordnerfreigabe) stecken
  **nicht** in der Sicherung und sind nach einer Neuinstallation weg.
