# Release-Testplan Narrimo

Dieser Plan wird vor jedem Release vollständig durchlaufen, vom Agenten über `/release-test` oder von Hand.
Er gilt für die **Release-APK** (R8, ReadyToRun, nur arm64): Manche Fehler gibt es nur dort, zum Beispiel der
SIGSEGV beim Abspielen in 1.0.

**Pflege:** Jede neue Funktion und jeder behobene Bug, der auf dem Gerät auffiel, bekommt hier einen Testfall,
im selben Commit wie der Code.

## Legende

| Feld | Bedeutung |
|---|---|
| **P1** | Kernfunktion. Schlägt sie fehl, gibt es kein Release. |
| **P2** | Wichtig. Ein Fehler wird behoben oder vom Product Owner bewusst akzeptiert. |
| **A** | Der Agent kann den Fall allein per adb prüfen. |
| **M** | Braucht einen Menschen, z. B. zum Hören, für einen System-Dialog, Bluetooth oder den Sperrbildschirm. Der Agent fragt nach. |
| **Testobjekte** | Alles, was ein Test anlegt, beginnt mit `ZZ Test`. Echte Playlisten, Downloads und Dateien des Nutzers werden nie verändert. Schreibende Tests laufen nur auf dem Testalbum (siehe Voraussetzungen). |

Nach **jedem** Testfall gilt zusätzlich: `ui.ps1 crashes` meldet nichts und `ui.ps1 alive` läuft.

## Voraussetzungen

- Gerät per adb verbunden, entsperrt und aufgeklappt (Hauptbildschirm).
- Lokale Musik ist vorhanden und der Ordnerzugriff ist erteilt.
- **Subsonic-Server ist in der App eingerichtet und verbunden.** Das macht der Entwickler selbst, der Agent gibt
  keine Zugangsdaten ein. Ist kein Server eingerichtet (Subsonic-Tab zeigt „Noch kein Subsonic-Server
  eingerichtet.“), weist der Agent darauf hin und wartet auf **„go“**, bevor die Tests starten.
- **Testalbum** für schreibende Tests (Cover einbetten): `Music/ZZ Test Album/` auf dem Gerät, ein Album mit
  mindestens 3 MP3- oder FLAC-Titeln ohne Cover. Fehlt es, fragt der Agent, aus welchem Album er es auf dem Gerät
  kopieren darf (`adb shell cp`, nichts wird auf den PC geladen).
- Mindestens ein Hörbuch mit mehreren Kapiteln.

---

## 0. Vor dem Bauen

| ID | Prio | Art | Prüfung | Erwartung |
|---|---|---|---|---|
| R-01 | P1 | A | `git status` | Sauber, auf `main`. |
| R-02 | P1 | A | `ApplicationVersion` und `ApplicationDisplayVersion` in `Bard.App.csproj` mit dem letzten Tag vergleichen | `ApplicationVersion` ist höher als beim letzten Release, die Display-Version ist neu. |
| R-03 | P1 | A | `fastlane/metadata/android/{de-DE,en-US}/changelogs/<ApplicationVersion>.txt` | Beide Dateien gibt es, sie beschreiben die Änderungen seit dem letzten Tag, höchstens 500 Zeichen. |
| R-04 | P1 | A | `dotnet test Bard.Core.Tests` | Alle Tests grün. |
| R-05 | P2 | A | Letzter CI-Lauf auf `main` (`gh run list -b main -L 1`) | Grün. |
| R-06 | P2 | A | Neue Texte in `AppResources.resx` | Jeder Schlüssel steht auch in `AppResources.de.resx` und umgekehrt. |

## 1. Installation & Start

| ID | Prio | Art | Schritte | Erwartung |
|---|---|---|---|---|
| S-01 | P1 | A | Release-APK über die vorhandene Installation installieren (`adb install -r`) | Klappt ohne Deinstallation. Daten bleiben: Playlisten, Hörbuch-Fortschritt und Jahresrückblick sind wie vorher. |
| S-02 | P1 | A | Kaltstart (`am force-stop`, dann starten), Zeit bis zum ersten Bild messen | Splash, danach die Bibliothek. Kein Absturz. Notieren: Startzeit aus `am start -W`. |
| S-03 | P1 | A | Alle vier Tabs nacheinander öffnen | Jeder Tab zeigt Inhalt oder einen sinnvollen Leer-Hinweis. Das Tab-Symbol des aktiven Tabs ist in der Akzentfarbe. |
| S-04 | P2 | A | Nach dem Kaltstart: zuletzt gespielter Titel im Mini-Player | Die Warteschlange vom letzten Beenden ist wieder da. |

## 2. Bibliothek (lokal)

| ID | Prio | Art | Schritte | Erwartung |
|---|---|---|---|---|
| L-01 | P1 | A | Bibliothek: Künstler, Alben und Titel ansehen und scrollen | Listen mit Covern, natürliche Sortierung („Track 2“ vor „Track 10“), kein Ruckeln oder Absturz beim schnellen Scrollen. |
| L-02 | P1 | A | Suche: Teil eines Künstlernamens eingeben | Treffer in Künstler/Alben/Titeln mit Zählern. Bei Unsinn: „Keine Treffer“. |
| L-03 | P1 | A | Künstler öffnen, dann Album öffnen | Albumseite mit Cover, Titeln in Track-Reihenfolge und Gesamtdauer. |
| L-04 | P1 | A | Albumseite: „Alle abspielen“ | Der erste Titel spielt. Der Mini-Player erscheint mit Titel und Cover und liegt **über** der Tab-Leiste. |
| L-05 | P2 | A | Albumseite: „Zufällig“ | Wiedergabe startet, die Reihenfolge in der Warteschlange ist gemischt. |
| L-06 | P2 | A | Einstellung „Singles ins Album einsortieren“ an und aus | Singles eines Künstlers erscheinen im passenden Album bzw. wieder einzeln. |
| L-07 | P2 | A | Titel-Menü (⋮): „Als Nächstes abspielen“ | Hinweis erscheint, der Titel steht in der Warteschlange direkt nach dem aktuellen. |
| L-08 | P1 | A | Subsonic-Album herunterladen, **ohne Neustart und ohne Herunterziehen** in die Bibliothek wechseln; danach den Download löschen und wieder in die Bibliothek | Das Album erscheint sofort in der Bibliothek und ist nach dem Löschen sofort wieder weg (Bug aus dem Release-Test vom 02.12.2026: Album fehlte bzw. blieb stehen, Abspielen scheiterte stumm). |

## 3. Wiedergabe & Player

| ID | Prio | Art | Schritte | Erwartung |
|---|---|---|---|---|
| P-01 | P1 | A | Lokalen Titel abspielen, 15 s warten | Die Position läuft weiter. `dumpsys media_session` zeigt state=PLAYING. **Kein SIGSEGV** (Regression aus 1.0). |
| P-02 | P1 | M | Ton hören | Der Ton ist sauber, ohne Knacksen. |
| P-03 | P1 | A | Mini-Player antippen | Der Player öffnet sich mit großem Cover, Titel, Künstler und Fortschrittsbalken. |
| P-04 | P1 | A | Pause / Play / Weiter / Zurück | Der Zustand wechselt sofort, Titel und Cover aktualisieren sich bei Weiter/Zurück. |
| P-05 | P1 | A | Im Fortschrittsbalken auf etwa 50 % ziehen | Die Wiedergabe springt dorthin und läuft weiter. |
| P-06 | P2 | A | Zufall an/aus, Wiederholen durchschalten (aus → alle → eins) | Symbole und Verhalten stimmen. Bei „eins“ startet derselbe Titel am Ende neu. |
| P-07 | P2 | A | Songtext öffnen bei einem Titel mit synchronisiertem Text | Die aktuelle Zeile ist hervorgehoben und scrollt mit. Ohne Text: „Kein Songtext gefunden“. |
| P-08 | P1 | A | Warteschlange öffnen | Die Abschnitte „Jetzt läuft“, „Als Nächstes“ und „Vorher“ stimmen. Ein Titel antippen spielt ihn. |
| P-09 | P1 | A | App in den Hintergrund (Home), 30 s warten | Die Wiedergabe läuft weiter, die Medien-Benachrichtigung ist da (`dumpsys notification`). |
| P-10 | P1 | M | Benachrichtigung und Sperrbildschirm: Pause/Weiter | Funktioniert und zeigt das Cover. |
| P-11 | P2 | M | Kopfhörer/Bluetooth trennen | Die Wiedergabe pausiert. |
| P-12 | P2 | A | Im Player „Player schließen“ (Pfeil nach unten) | Die Player-Seite klappt zu, die Wiedergabe läuft weiter, der Mini-Player ist da. |
| P-13 | P1 | A | Wiedergabe läuft, App per `am force-stop` beenden, neu starten | Die Warteschlange und der letzte Titel sind wieder da. |
| P-14 | P1 | A | Titel abspielen, dessen Datei fehlt: Ein kleines Album herunterladen, in der Bibliothek anzeigen lassen, den Download löschen und den Titel z. B. aus der Warteschlange oder einer Playlist mit einem weiteren Titel danach abspielen | Hinweis „„…“ lässt sich nicht abspielen“, danach springt der Player zum nächsten Titel. Ist es der letzte, bleibt er stehen, ohne endlos zu wiederholen (auch mit „Alle wiederholen“). |
| P-15 | P1 | A | Album mit eingebetteten Covern abspielen und mindestens 20× „Weiter“ tippen (auch schnell hintereinander), danach 2 Titelwechsel am Titelende abwarten | Titel und Cover wechseln jedes Mal. **Kein SIGSEGV in `GetByteArrayRegion`** (`adb logcat -b crash`), Regression aus 1.0 und 1.2. |

## 4. Hörbücher

| ID | Prio | Art | Schritte | Erwartung |
|---|---|---|---|---|
| H-01 | P1 | A | Tab Hörbücher | Bücher mit Cover, Kapitelanzahl, Dauer und Fortschritt in %. Neue Bücher haben das Label „Neu“. |
| H-02 | P1 | A | Hörbuch starten, 20 s laufen lassen, pausieren | Der Fortschritt in der Liste steigt. „Weiterhören“ zeigt das Buch. |
| H-03 | P1 | A | App beenden (force-stop), neu starten, Buch fortsetzen | Die Wiedergabe setzt an der gespeicherten Stelle fort, höchstens wenige Sekunden früher. |
| H-04 | P2 | A | Im Buch-Fortschrittsbalken (ganzes Buch) springen | Das richtige Kapitel und die richtige Position werden gewählt. |
| H-05 | P2 | A | Hörbuch-Cover suchen (Menü → Cover suchen) und **abbrechen** | Die Suche zeigt Ergebnisse oder einen sinnvollen Hinweis. Beim Abbrechen bleibt alles unverändert. |

## 5. Playlisten

Alle Tests arbeiten nur mit Playlisten, deren Name mit `ZZ Test` beginnt, und löschen sie am Ende.

| ID | Prio | Art | Schritte | Erwartung |
|---|---|---|---|---|
| PL-01 | P1 | A | Neue Playlist `ZZ Test 1` anlegen | Sie erscheint in der Liste mit einem berechneten Cover. |
| PL-02 | P1 | A | 3 lokale Titel und 1 Subsonic-Titel hinzufügen (über das Titel-Menü) | Hinweis „hinzugefügt“. Bei einem doppelten Titel kommt „schon in der Playlist“. |
| PL-03 | P1 | A | Playlist öffnen und abspielen | Alle Titel in der richtigen Reihenfolge, auch der Subsonic-Titel. |
| PL-04 | P2 | A | Titel umsortieren und einen entfernen | Die Reihenfolge bleibt nach Verlassen und Öffnen der Playlist erhalten. |
| PL-05 | P2 | A | ⋮ → „Cover ändern“: „Titelbild“, danach „Album-Mosaik“ | Das Cover ändert sich jeweils sichtbar. |
| PL-06 | P2 | A | Umbenennen in `ZZ Test 2` | Der neue Name steht in der Liste und auf der Seite. |
| PL-07 | P2 | A | Teilen als Text / M3U | Das Android-Teilen-Menü öffnet sich. Danach abbrechen, nichts senden. |
| PL-08 | P2 | A | Als M3U8 speichern, danach dieselbe Datei importieren | Eine Datei wird angelegt. Der Import erzeugt eine Playlist mit denselben Titeln und meldet fehlende Titel. |
| PL-09 | P2 | A | „Alle Playlisten sichern“ (ZIP) | ZIP angelegt. |
| PL-10 | P1 | A | Alle `ZZ Test`-Playlisten löschen (mit Bestätigung) | Sie sind weg, alle anderen Playlisten sind unverändert (Anzahl vorher/nachher vergleichen). |

## 6. Subsonic

| ID | Prio | Art | Schritte | Erwartung |
|---|---|---|---|---|
| SU-01 | P1 | A | Tab Subsonic | Künstlerliste vom Server. Die Suche filtert. |
| SU-02 | P1 | A | Künstler → Album öffnen, einen Titel streamen | Die Wiedergabe startet innerhalb weniger Sekunden. Im Player steht die Quelle „gestreamt“. |
| SU-03 | P1 | A | Ein **kleines** Album herunterladen (wenige Titel, noch nicht heruntergeladen) | Fortschritt in der Benachrichtigung und auf der Downloads-Seite. Am Ende „heruntergeladen“ mit Größe. Cover und Songtexte sind eingebettet. |
| SU-04 | P2 | A | Einen weiteren Download starten und abbrechen | Der Abbruch klappt, es bleiben keine halben Dateien. |
| SU-05 | P1 | A | Nur der App das Netz entziehen: `cmd connectivity set-chain3-enabled true` und `cmd connectivity set-package-networking-enabled false de.brosef.narrimo`. **Kein Flugmodus**, weil adb über WLAN läuft und die Verbindung sonst abreißt. Dann das heruntergeladene Album abspielen. | Spielt offline. Songtexte gehen auch offline. Danach mit `set-package-networking-enabled true` und `set-chain3-enabled false` zurücksetzen. |
| SU-06 | P1 | A | Den Download aus SU-03 löschen (mit Bestätigung) | Die Dateien sind weg und das Album ist nicht mehr unter Downloads. Andere Downloads bleiben unverändert. |
| SU-07 | P2 | A | Einstellungen → Subsonic-Server → „Verbinden“ | Darunter erscheint „Verbunden ✓“ (der Status steht erst nach dem Tippen da). |

## 7. Einstellungen

| ID | Prio | Art | Schritte | Erwartung |
|---|---|---|---|---|
| E-01 | P1 | A | Design: Hell → Dunkel → System | Sofort umgestellt. Status- und Titelleiste passen dazu. Keine unlesbaren Texte (Screenshot je Design). |
| E-02 | P1 | A | Sprache: Englisch → Deutsch → System | Die ganze App wechselt die Sprache. Danach sind wieder die Einstellungen offen. Der Mini-Player liegt über der Tab-Leiste (Regression aus 1.0). Auf Englisch nach abgeschnittenen Texten suchen. |
| E-03 | P2 | M | Quelle: anderen Ordner wählen | Der System-Ordnerwähler erscheint. Danach abbrechen, der bisherige Ordner bleibt. |
| E-04 | P1 | A | Datensicherung: „Daten sichern“ | Eine Sicherungsdatei wird angelegt. Die Knöpfe stehen untereinander und sind nicht abgeschnitten. |
| E-05 | P1 | M | Sicherung aus E-04 wiederherstellen | Meldung „nichts Neues“ oder eine Zusammenfassung. Keine Duplikate in Playlisten oder im Verlauf. |
| E-06 | P2 | A | „Fehlende Cover einbetten“ **nur mit dem Testalbum** als einziger Quelle mit fehlenden Covern, sonst überspringen und nachfragen | Fortschritt, dann „x Cover eingebettet“. Das Testalbum zeigt danach ein Cover. |

## 8. Cover-Suche

| ID | Prio | Art | Schritte | Erwartung |
|---|---|---|---|---|
| C-01 | P1 | A | Testalbum → Menü → „Cover suchen“ | Ergebnisse mit Vorschaubildern. Freitext-Suche geht. Bei Unsinn: „Keine Ergebnisse“. |
| C-02 | P1 | A | Ein Ergebnis wählen und bestätigen | Bei Android-Schreibrechte-Dialog: erlauben (M, falls nötig). Danach „Cover gespeichert“, das neue Cover ist sofort in Liste, Albumseite und Player zu sehen. |
| C-03 | P2 | M | „Eigenes Bild“ wählen | Der Bildwähler öffnet sich. Ein Bild wählen, es wird eingebettet. |

## 9. Jahresrückblick

| ID | Prio | Art | Schritte | Erwartung |
|---|---|---|---|---|
| J-01 | P1 | A | Jahresrückblick öffnen (Symbol in der Titelleiste) | Alle Abschnitte laden: Top-Titel, Künstler, Alben, Genres, Zeitstrahl, Rekorde, Neuentdeckungen. Jeder Titel hat sein eigenes Cover (Regression aus 1.0: gleiche Cover in Listen). |
| J-02 | P2 | A | Ein anderes Jahr bzw. eine andere Ansicht wählen | Die Daten wechseln, ein leeres Jahr zeigt den Hinweis „Nichts aufgezeichnet“. |
| J-03 | P2 | M | „Top 50 als Playlist“. Gibt es die Playlist schon, überschreibt das eine Playlist des Nutzers: dann nur nach Rückfrage. | Hinweis „angelegt“ oder „aktualisiert“. Die Playlist existiert. Hat sie vorher nicht existiert, wieder löschen. |
| J-04 | P1 | A | Einen Titel 40 s hören, Jahresrückblick neu öffnen | Die gehörte Zeit ist gestiegen. |

## 10. Robustheit

| ID | Prio | Art | Schritte | Erwartung |
|---|---|---|---|---|
| X-01 | P1 | A | Während der Wiedergabe drehen (`accelerometer_rotation` merken und auf 0, `user_rotation 1`, danach alles zurück) | Die App bleibt im Hochformat (seit 1.2 festgelegt), kein Absturz, die Wiedergabe läuft weiter. |
| X-02 | P2 | M | Zuklappen → Außendisplay → aufklappen | Die App läuft weiter, Layout ok. |
| X-03 | P1 | A | Hintergrund-Kill bei pausierter Wiedergabe (`am kill`), dann zurück zur App | Kein Absturz, der Zustand wird wiederhergestellt. |
| X-04 | P2 | A | Schnell zwischen Tabs wechseln (20× in Folge) | Kein Absturz, keine leeren Seiten. |
| X-05 | P1 | A | Am Ende: kompletter `logcat` des Testlaufs nach `Exception` durchsuchen | Keine unbehandelten Ausnahmen. Behandelte Ausnahmen mit Grund dokumentieren. |
