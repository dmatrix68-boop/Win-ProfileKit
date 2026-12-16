# Projekt-Notizen für Claude

## Zusammenarbeit

- **Anrede: Du.** Wir duzen uns – auch in Antworten, Rückfragen und Zusammenfassungen.
- Antworten auf Deutsch, sofern nicht anders gewünscht.
- **README in zwei Sprachen, immer synchron:** `README.md` (Englisch, Standard) und `README.de.md`
  (Deutsch) haben denselben Aufbau und Inhalt. Jede Änderung an einer der beiden im selben Commit
  auch in der anderen nachziehen.
- Verbindliche Anforderungen stehen in `SPEC.md`. Weicht eine Änderung davon ab,
  zuerst `SPEC.md` anpassen und die Abweichung im PR begründen.

## Projekt

Win-ProfileKit erfasst App- und Windows-Einstellungen eines Referenzbenutzers als
Module/Profile und wendet sie auf beliebige Benutzer an (Windows 11 x64, winget,
OEM-Skriptlauf). Verwandtes Repo: `dmatrix68-boop/OEM-script-gen`.

## Aufbau

| Pfad | Inhalt |
|---|---|
| `src/ProfileKit.Core` | plattformneutrale Logik – **keine** Windows-APIs hier |
| `src/ProfileKit.Windows` | Registry, Offline-Hives, Benutzer, winget, P/Invoke |
| `src/ProfileKit.Cli` | `profilekit.exe` |
| `src/ProfileKit.App` | WinUI-3-Oberfläche `profilekit-gui.exe` – liest über Core/Windows, führt Aktionen über `profilekit.exe` aus |
| `src/ProfileKit.Launcher` | Starter `profilekit-gui.exe` im Root der Release-Pakete (.NET Framework 4.8) – prüft im Light-Paket die Runtimes (.NET, Windows App Runtime) und startet `app\profilekit-gui.exe` |
| `tests/ProfileKit.Core.Tests` | xUnit-Tests für Core |
| `rules/apps`, `rules/windows` | Regelkatalog (JSON, eine Datei je Modul) |

## Bauen und testen

Ziel ist .NET 11. Die Zielplattform steht in `Directory.Build.props` (`PkTfm`).

```bash
dotnet build ProfileKit.sln
dotnet test tests/ProfileKit.Core.Tests
```

Die Oberfläche (`src/ProfileKit.App`) ist nicht in `ProfileKit.sln`: Der XAML-Compiler läuft nur unter
Windows. Sie wird im CI-Job `gui` gebaut und beim Start geprüft (`tools/gui-startup-test.ps1`).
Für Visual Studio gibt es `ProfileKit.VS.slnx` mit allen Projekten (Startprojekt: Oberfläche). Der
normale Build der Oberfläche baut die CLI self-contained mit und legt sie daneben (Target
`PkCopyCliForLocalRun`, nicht beim Veröffentlichen).
Die Version steht nirgends fest im Code: Ohne `-p:Version` liest `Directory.Build.targets` den letzten
Git-Tag `vX.Y.Z` (ohne Git: 0.0.0). Ein neues Release ist ein neuer Tag, keine Änderung an Dateien.
Release-Pakete baut `tools/build-release.ps1` – nach `dist\` im Repo-Root (von Git ignoriert),
lokal, im CI-Job `dist` (Artefakt `Win-ProfileKit-dist`) und in `release.yml` (dasselbe Skript, dort mit `-Smoke`). Änderungen am Paketaufbau nur im Skript.
Texte der Oberfläche stehen in `src/ProfileKit.Core/Text/LocalizerUi.cs`; in XAML `{l:Loc Key=…}`.
Ein Test prüft, dass jeder verwendete Schlüssel in beiden Sprachen existiert.

Im Linux-Container gibt es nur das .NET-8-SDK aus den Ubuntu-Paketen; dort mit
`-p:PkTfm=net8.0` bauen und testen. Windows-Projekte bauen dank
`EnableWindowsTargeting` auch unter Linux, laufen dort aber nicht. Maßgeblich ist die
CI auf `windows-latest` (`.github/workflows/build.yml`).

## Regeln für den Code

- Core-Code muss C# 12 kompatibel bleiben (lokaler Build mit SDK 8).
- Pfade in Modulen/Paketen **immer** mit Token (`%APPDATA%` …), nie absolut.
- Registry-Zugriffe nur über `IRegistryBackend`; neue Logik mit In-Memory-Backend testen.
- KI-Ergebnisse sind Vorschläge: nie ungeprüft ausführen, nie schreibende Werkzeuge
  für den Agenten.
- Keine Passwörter, Tokens oder DPAPI-Daten in Regeln aufnehmen. Stehen sie in einer
  benötigten Konfigurationsdatei, die Einträge über `redact` entfernen (SPEC 3.3).
- Lizenz-Keyfiles neben Einstellungen oder Programm (z. B. `rarreg.key`, `pkey.txt`) gehören
  in die Regel, immer mit `"kind": "Keyfile"`.
- KI-Vorschläge vor der Übernahme in den Katalog prüfen: Keyfiles vorhanden? Zugangsdaten
  per `redact` entfernt? Notizen auf Deutsch, Herkunft `Catalog`.
- Alle Texte für Benutzer zweisprachig (DE/EN) über `Localizer`.
- Neue Katalogregel: winget-ID angeben, Caches/Logs in `excludes`, Quelle der
  Information im Feld `notes`.
