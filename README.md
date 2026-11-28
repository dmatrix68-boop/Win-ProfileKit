# Win-ProfileKit

*Deutsch · [English below](#english)*

Erfasst die Einstellungen installierter Programme und die Windows-Einstellungen eines
Referenzbenutzers als wiederverwendbare **Profile** und wendet sie auf **beliebige
Benutzer** an – inklusive winget-Installation fehlender Programme. Gedacht für
Testbenutzer auf Installations-VMs und für den OEM-Skriptlauf
([OEM-script-gen](https://github.com/dmatrix68-boop/OEM-script-gen)).

> Status: Core + CLI, Lernmodus, MCP-Server, KI-Anbindung und WinUI-3-Oberfläche.
> Einbindung in den OEM-Skriptgenerator folgt – siehe [SPEC.md](SPEC.md).

## Funktionen (Phase 1)

* **Regelkatalog** (`rules/`): je Programm, welche Dateien und Registry-Schlüssel dazugehören –
  aktuell 101 Programme (u. a. PowerToys, Windows Terminal, Total Commander und WinRAR inkl.
  Keyfile, Everything, XnView MP, VLC, HandBrake, Ditto, RustDesk, UniGetUI, Windhawk, Adobe Acrobat, calibre, Git, VS Code, foobar2000, Plex, Discord …) und Windows-Module
  für Maus, Design, Zwischenablageverlauf, Explorer und Taskleiste. Noch offene Programme:
  [rules/KANDIDATEN.md](rules/KANDIDATEN.md).
* **Erfassen** vom aktuellen oder einem anderen Benutzer; Pfade werden neutral gespeichert
  (`%APPDATA%\…`), Caches und Logs ausgeschlossen.
* **Anwenden** auf den aktuellen Benutzer, einen anderen Benutzer (auch abgemeldet – der Hive
  wird offline geladen), das Default-Profil oder einen **neu angelegten** Benutzer.
  Profilpfade in Dateien und Registry-Werten werden auf den Zielbenutzer umgeschrieben.
* **Lernmodus**: `learn start` → Einstellungen im Programm ändern → `learn stop --id <modul>`
  erzeugt aus dem Vorher/Nachher-Vergleich eine Regel (Rauschen wie Caches, Logs und MRU-Listen
  wird herausgefiltert).
* **KI-Suche**: `ai discover --app <Programm>` lässt eine KI die Speicherorte ermitteln – über
  Claude Code, Codex CLI (ChatGPT-Konto), GitHub Copilot CLI, eine lokale Ollama-Installation oder OpenRouter. Über `mcp install` steht dieselbe
  Funktion direkt in Claude Desktop zur Verfügung. Die KI kann nur lesen, Zugangsdaten und
  Lizenzdateien bekommt sie nie zu sehen; ihre Ergebnisse sind Vorschläge, die du mit
  `ai accept` übernimmst.
* **winget**: fehlende Programme vor dem Konfigurieren installieren (`--install`).
* **Sicherung** vorhandener Dateien und Werte vor dem Überschreiben, **Trockenlauf** mit `--dry-run`.
* Zweisprachig (DE/EN), Profil als Ordner oder `.pkprofile`-Archiv.

## Oberfläche

`profilekit-gui.exe` (WinUI 3) bietet dieselben Funktionen mit Fenstern: Profil erfassen
(Programme ankreuzen, „Installierte markieren“; die Liste zeigt je Quelle nur Programme, zu denen dort
Einstellungen existieren), Sammeln aller installierten Programme – auch direkt auf eine Netzwerkfreigabe
(`\\NAS\Profile\…` als Zielordner), Profil anwenden (aktueller, anderer, neuer Benutzer
oder Default-Profil, mit Trockenlauf), Lernmodus, KI-Suche (Claude Code, ChatGPT/Codex CLI, GitHub Copilot CLI,
Ollama oder OpenRouter – umschaltbar) mit Stapelmodus, Auswahl aus dem Trockenlauf und Vorschlagsliste sowie
die Einstellungen für KI-Stufen, OpenRouter-Key und Claude Desktop. Alle Aktionen laufen über
`profilekit.exe`, deren Ausgabe im Protokoll unten erscheint. Ohne Administratorrechte bietet die
Oberfläche einen Neustart als Administrator an. Fensterposition und -größe bleiben zwischen den Starts
erhalten. Das Programmsymbol liegt als SVG in `assets/icon/`; `node tools/make-icon.js` erzeugt daraus die `.ico`.

## Download

Unter [Releases](https://github.com/dmatrix68-boop/Win-ProfileKit/releases/latest):

| Datei | Inhalt |
|---|---|
| `Win-ProfileKit-<version>-win-x64.zip` | **Empfohlen.** Oberfläche + CLI, self-contained – entpacken, `profilekit-gui.exe` starten, keine Installation nötig. |
| `Win-ProfileKit-<version>-win-x64-net10.zip` | Kleinere Variante für Rechner mit .NET 10 Runtime. `profilekit-gui.exe` prüft die Runtime, installiert sie bei Bedarf (offizieller Microsoft-Installer, Signatur wird geprüft, Adminrechte nötig) und startet die Oberfläche. |
| `profilekit-cli-<version>-win-x64.zip` | Nur `profilekit.exe` + Regelkatalog, self-contained – für den OEM-Lauf. |
| `SHA256SUMS.txt` | Prüfsummen. |

Im entpackten Ordner liegen nur `profilekit-gui.exe` (kleiner Starter), `profilekit.exe` (CLI),
`rules\` (Regelkatalog) und `app\` (die eigentliche Oberfläche mit allen Abhängigkeiten).

Für Skripte: `powershell -ExecutionPolicy Bypass -File app\Install-DotNetRuntime.ps1 [-CheckOnly]`
(Exitcode 0 = Runtime vorhanden/installiert, 2 = fehlt bei `-CheckOnly`, 1 = Fehler).

## Beispiele

```bat
:: Profil vom aktuellen Benutzer erfassen
profilekit capture --out \\nas\profile\Dev --name Dev --modules notepadplusplus,7zip,windows.*

:: alle installierten Programme mit Regel erfassen, zusätzlich als Archiv
profilekit capture --out D:\Profile\Alles --installed --modules windows.* --zip

:: auf einen neuen Testbenutzer anwenden, fehlende Programme installieren (als Administrator)
profilekit apply --profile \\nas\profile\Dev --create-user test1 --admin --install

:: Umzug über eine Netzwerkfreigabe – auf dem alten Rechner (direkt von der Freigabe gestartet):
\\nas\tools\profilekit.exe collect --out \\nas\profile
:: … auf dem neuen Rechner: abgleichen, dann Fehlendes installieren oder nur Vorhandenes konfigurieren
profilekit compare --profile \\nas\profile\ALT-PC_max
profilekit apply --profile \\nas\profile\ALT-PC_max --current-user --install
profilekit apply --profile \\nas\profile\ALT-PC_max --current-user --installed-only

:: aus der VHDX einer heruntergefahrenen Hyper-V-VM (als Administrator)
profilekit vhdx users --vhdx "D:\Hyper-V\Test-VM\Virtual Hard Disks\Test-VM.vhdx"
profilekit collect --vhdx "D:\Hyper-V\Test-VM\Virtual Hard Disks\Test-VM.vhdx" --user test1 --out \\nas\profile

:: im OEM-Lauf (Phase 2, Benutzerkontext)
profilekit apply --profile C:\Install\ProfileKit\Profiles\Dev --current-user --install
```

Regel für ein neues Programm lernen:

```bat
profilekit learn start
:: … Programm öffnen, Einstellungen ändern, Programm schließen …
profilekit learn stop --id wiztree --name WizTree --winget AntibodySoftware.WizTree
```

Regel per KI ermitteln:

```bat
profilekit ai status                              :: was ist installiert, welche Stufe wird genutzt?
profilekit ai discover --app WizTree --winget AntibodySoftware.WizTree
profilekit ai accept wiztree

:: alle Programme eines OEM-Projekts ohne Regel nacheinander untersuchen
profilekit ai discover --from-oemproj MusterPC2.oemproj.json --dry-run
profilekit ai discover --from-oemproj MusterPC2.oemproj.json

:: lokal mit Ollama (Modellwahl: siehe „Lokale KI mit Ollama“)
profilekit ai discover --app WizTree --provider ollama --model qwen3.8-profilekit

:: in Claude Desktop nutzen
profilekit mcp install
```

Alle Befehle: `profilekit help`.

## Lokale KI mit Ollama

Die KI-Suche ist ein Agenten-Ablauf mit Tool-Calling (bis zu 30 Schritte, Prüfung am Dateiinhalt,
JSON-Regel mit `redact` und Keyfiles). Kleine Modelle (7–9 B) brechen dabei oft ab oder rufen
Werkzeuge mit fehlerhaften Argumenten auf. Empfehlung für eine GPU mit 24 GB (z. B. RTX 4090):
**`qwen3.8:27b`** (Q4_K_M, ca. 18 GB). Die Q8-Variante (ca. 30 GB) passt nicht vollständig in den
Grafikspeicher und läuft dann deutlich langsamer.

**Kontextgröße festlegen:** Win-ProfileKit spricht Ollama über die OpenAI-kompatible API (`/v1`)
an; dort lässt sich `num_ctx` nicht pro Anfrage setzen, es gilt der Wert des Modells. `read_file`
liefert bis zu 32 KB je Aufruf (max. 128 KB) – ist der Kontext zu klein, schneidet Ollama ohne
Meldung den Anfang ab, also den System-Prompt mit den Regeln. Deshalb eine eigene Variante anlegen:

Datei `Modelfile`:

```
FROM qwen3.8:27b
PARAMETER num_ctx 65536
```

```bat
ollama pull qwen3.8:27b
ollama create qwen3.8-profilekit -f Modelfile
```

Die Variante nutzt dieselben Gewichte (kein zusätzlicher Speicherplatz) und wird in der
Oberfläche oder mit `--model qwen3.8-profilekit` ausgewählt.

**KV-Cache verkleinern** (vor dem Start von Ollama setzen, danach Ollama-App neu starten):

```bat
setx OLLAMA_FLASH_ATTENTION 1
setx OLLAMA_KV_CACHE_TYPE q8_0
```

Damit läuft `qwen3.8-profilekit` auf einer RTX 4090 mit 64K Kontext vollständig auf der GPU
(`ollama ps` → `100% GPU`). Hinweis: Qwen3.8 denkt standardmäßig vor der Antwort nach – gründlicher,
im Stapelmodus über viele Programme aber spürbar langsamer.

## Bauen

.NET 10 SDK, Windows 11 x64:

```bat
dotnet build ProfileKit.sln -c Release
dotnet test tests\ProfileKit.Core.Tests
dotnet publish src\ProfileKit.Cli -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o artifacts\profilekit
```

Die CI baut auf `windows-latest`, führt die Unit-Tests und einen Integrationstest
(`tools/smoke-test.ps1`: Benutzer anlegen, Offline-Hive, Default-Profil) aus und stellt
`profilekit.exe` als Artefakt bereit. Ein Tag `v*` (z. B. `git tag v1.1.0 && git push origin v1.1.0`)
startet `release.yml`, das die Release-Pakete baut, testet und als GitHub-Release veröffentlicht.

## Grenzen

Passwörter, DPAPI-geschützte Daten und Lizenzaktivierungen werden nicht übertragen
(Ausnahme: Keyfiles wie `rarreg.key`). Startmenü-Layout und Taskleisten-Pins sind nicht
enthalten. Details: [SPEC.md](SPEC.md), Abschnitt 8.

---

## English

Win-ProfileKit captures app settings and Windows preferences of a reference user into
reusable **profiles** and applies them to **any user** – current, another (offline hive),
the Default profile or a newly created one – with winget installs for missing programs and
rewriting of profile paths inside files and registry values. Built for test users on
installation VMs and for unattended OEM setup runs.

Run `profilekit help --lang en` for all commands. Requirements and roadmap: [SPEC.md](SPEC.md)
(German).

Local AI with Ollama: on a 24 GB GPU (e.g. RTX 4090) use `qwen3.8:27b` and create a variant with a
fixed context (`PARAMETER num_ctx 65536`, see the German section „Lokale KI mit Ollama“) – the
OpenAI-compatible `/v1` API cannot set `num_ctx` per request, and a too small context silently drops
the system prompt.

Download from [Releases](https://github.com/dmatrix68-boop/Win-ProfileKit/releases/latest):
`Win-ProfileKit-<version>-win-x64.zip` (recommended, self-contained, no install needed),
`Win-ProfileKit-<version>-win-x64-net10.zip` (smaller, needs the .NET 10 runtime –
`profilekit-gui.exe` checks for it, installs it if missing and starts the GUI) or
`profilekit-cli-<version>-win-x64.zip` (CLI only, for the OEM run).

## Lizenz / License

Apache-2.0
