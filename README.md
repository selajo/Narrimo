# Bard

Musik- und Hörbuch-Player für Android (später auch iOS), gebaut mit .NET MAUI.

- lokale Musik abspielen
- Subsonic-Server (Navidrome, Airsonic, Gonic …): streamen und herunterladen
- Hörbücher mit gespeichertem Fortschritt
- Jahresrückblick: meistgehörte Titel, Künstler, Alben und Genres, Hörverlauf, Rekorde und Neuentdeckungen

## Aufbau

| Projekt | Inhalt |
|---|---|
| `Bard.Core` | Plattformunabhängig: Modelle, `IPlayer`, Subsonic-Client, Hörbuch-Fortschritt (SQLite) |
| `Bard.App` | MAUI-App: UI, ViewModels; `Platforms/Android/Playback` enthält den Media3-Player |
| `Bard.Core.Tests` | xUnit-Tests für `Bard.Core` |

## Bauen & Starten

```bash
dotnet test Bard.Core.Tests                         # Tests
dotnet build Bard.App -f net10.0-android            # bauen
dotnet build Bard.App -f net10.0-android -t:Run     # auf Gerät/Emulator installieren und starten
```

iOS kann nur auf einem Mac gebaut werden; dafür fehlt noch eine `IPlayer`-Implementierung mit AVPlayer.
