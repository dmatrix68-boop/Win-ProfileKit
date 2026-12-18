<p align="center"><img src="assets/icon/profilekit-256.png" width="128" alt="Win-ProfileKit-Logo"></p>

# Win-ProfileKit

*[English](README.md) · Deutsch*

Erfasst die Einstellungen installierter Programme und die Windows-Einstellungen eines
Referenzbenutzers als wiederverwendbare **Profile** und wendet sie auf **beliebige
Benutzer** an – inklusive winget-Installation fehlender Programme. Gedacht für
Testbenutzer auf Installations-VMs, für den Umzug auf einen neuen Rechner und für den
OEM-Skriptlauf ([OEM-script-gen](https://github.com/dmatrix68-boop/OEM-script-gen)).

Windows 11 x64 · Oberfläche (WinUI 3) und Kommandozeile · Deutsch/Englisch ·
Anforderungen und Fahrplan: [SPEC.md](SPEC.md)

<p align="center"><img src="docs/screenshots/de/capture.png" width="800" alt="Win-ProfileKit: Profil erfassen"></p>

## Funktionen

* **Regelkatalog** (`rules/`): je Programm, welche Dateien und Registry-Schlüssel dazugehören –
  aktuell 106 Programme (u. a. PowerToys, Windows Terminal, Total Commander, WinRAR inkl. Keyfile,
  Everything, XnView MP, VLC, HandBrake, Ditto, RustDesk, UniGetUI, Windhawk, Adobe Acrobat,
  calibre, Git, VS Code, foobar2000, Plex, Discord …) und Windows-Module für Maus,
  Mauszeiger und Toucheingabe, Farben, Hintergrund, Designs, Sperrbildschirm, Start, Taskleiste,
  Schriftarten, Texteingabe, Dynamische Beleuchtung, Geräteverwendung, Kontextmenü, Datenschutz, Tastatur, Spielen, Zwischenablageverlauf und Explorer. Offene und bewusst abgelehnte Programme:
  [rules/KANDIDATEN.md](rules/KANDIDATEN.md).
* **Quellen**: dieser PC (aktueller oder anderer Benutzer), die **VHDX** einer heruntergefahrenen
  Hyper-V-VM oder ein **anderer Rechner im Netzwerk** (`\\PC\C$`, Benutzer dort abgemeldet).
* **Erfassen**: Pfade werden neutral gespeichert (`%APPDATA%\…`), Caches und Logs ausgeschlossen,
  Zugangsdaten per `redact` entfernt, Lizenz-Keyfiles (z. B. `rarreg.key`) mitgenommen. Ausgabe als
  Ordner, als `.pkprofile`-Archiv oder beides; das Archiv wahlweise mit **7-Zip in maximaler
  Kompression** (`--7z`, meist deutlich kleiner). Anwenden liest beide Archivformate.
* **Sammler** (`collect`): alle installierten Programme mit Regel plus Windows-Einstellungen und
  Inventar in einem Schritt – auch direkt auf eine Netzwerkfreigabe.
* **Anwenden** auf den aktuellen Benutzer, einen anderen Benutzer (auch abgemeldet – der Hive wird
  offline geladen), das Default-Profil oder einen **neu angelegten** Benutzer. Profilpfade in
  Dateien und Registry-Werten werden auf den Zielbenutzer umgeschrieben. **Abgleich** mit dem
  Zielrechner (installiert / per winget installierbar / fehlt) und wahlweise nur Programme, die dort
  schon installiert sind.
* **winget**: fehlende Programme vor dem Konfigurieren installieren (`--install`).
* **Sicherung** vorhandener Dateien und Werte vor dem Überschreiben, **Trockenlauf** mit `--dry-run`.
* **Profile zusammenführen** (`merge`): mehrere Profile zu einem vereinen, z. B. die Programme
  eines Benutzers mit den Windows-Einstellungen eines anderen. Doppelte Module kommen aus dem
  späteren Profil (mit `--prefer-first` aus dem früheren); `--skip` lässt einzelne Module weg, bei
  Bedarf nur in einem Profil (`winrar@1`); jedes Modul behält seinen Quellbenutzer für das
  Umschreiben der Pfade.
* **Profile bearbeiten** (`profile delete | update`): einzelne Module aus einem gespeicherten Profil
  entfernen oder neu erfassen – eines, mehrere oder das ganze Profil. Ein Update liest vom Benutzer laut
  Profil (wenn es von diesem PC stammt) oder von einem gewählten Benutzer dieses PCs; `.pkprofile`-Archive
  werden in ihrem Format (ZIP/7z) neu geschrieben.
* **Backup-Jobs** (`backup`): die gewählten Module regelmäßig (täglich, wöchentlich, monatlich oder
  bei der Anmeldung) als neue Version in einen Ordner sichern – auch auf ein Netzlaufwerk. Die Jobs
  stehen in der Windows-Aufgabenplanung (`\Win-ProfileKit\Backup`), laufen ohne Fenster unter dem
  eigenen Konto und behalten die neuesten *n* Versionen (die älteste wird gelöscht).
* **Lernmodus**: `learn start` → Einstellungen im Programm ändern → `learn stop --id <modul>`
  erzeugt aus dem Vorher/Nachher-Vergleich eine Regel (Rauschen wie Caches, Logs und MRU-Listen
  wird herausgefiltert).
* **KI-Suche**: eine KI ermittelt die Speicherorte eines Programms – über Claude Code, Codex CLI
  (ChatGPT-Konto), GitHub Copilot CLI, eine lokale Ollama-Installation oder OpenRouter. Über
  `mcp install` steht dieselbe Funktion in Claude Desktop zur Verfügung. Die KI kann nur lesen,
  Zugangsdaten und Lizenzdateien bekommt sie nie zu sehen; ihre Ergebnisse sind Vorschläge, die du
  übernimmst oder verwirfst. **Stapelmodus** für alle Programme ohne Regel (aus einem OEM-Projekt,
  einem winget-Export oder den installierten Programmen) mit Auswahl aus dem Trockenlauf; bereits
  geprüfte und abgelehnte Programme ([rules/rejected.list](rules/rejected.list)) schlägt er nicht erneut vor,
  ebenso wenig Programme, die du **dauerhaft ignorierst** („keine Einstellungen“, eigene Liste in
  `%LOCALAPPDATA%\Win-ProfileKit\ignored.list`).
  **Kennzahlen**: Token/s je Schritt und eine Statistik am Ende (Token, Geschwindigkeit, Dauer,
  Kosten).

## Oberfläche

`profilekit-gui.exe` (WinUI 3) bietet dieselben Funktionen mit Fenstern:

* **Erfassen** – Quelle wählen (*Dieser PC*, *VHDX-Image*, *Netzwerk*), Benutzer der Quelle wählen,
  Programme ankreuzen. Die Liste zeigt je Benutzer, zu welchen Programmen Einstellungen existieren.
  „Alles Installierte sammeln“ startet den Sammler; als Zielordner geht auch eine Freigabe
  (`\\NAS\Profile\…`).
* **Anwenden** – aktueller, anderer oder neuer Benutzer bzw. Default-Profil, Abgleich mit diesem
  Rechner, Trockenlauf.
* **Lernmodus**, **KI-Suche** (KI-Stufe umschaltbar, Stapelmodus, Vorschlagsliste),
  **Tools** (Profile zusammenführen: `.pkprofile`-Dateien oder Ordner wählen, Reihenfolge festlegen,
  Profil aufklappen und Module abwählen (Alle/Keine), Vorschau doppelter und ersetzter Module; **Profil-Editor**:
  alle Profile eines Ordners, Profil aufklappen und Einträge sehen, „Alle selektieren“/„Alle deselektieren“,
  angekreuzte Einträge löschen oder aktualisieren oder das ganze Profil aktualisieren – nach einer Rückfrage,
  die Profil und Quellbenutzer des Updates nennt; **Regel-Editor**:
  Liste aller Regeln, angekreuzte im eigenen Editor öffnen oder in den Papierkorb verschieben, „dauerhaft
  ignorieren“ zurücknehmen; **Backup**: Backup-Jobs der Aufgabenplanung anzeigen, ändern, sofort ausführen
  und löschen – neue Jobs entstehen über „Backup-Job erstellen …“ auf der Seite *Erfassen* mit den dort
  angekreuzten Modulen; Zeitplan, Zielordner, Format und Anzahl der Versionen), **Einstellungen** (Sprache, Farbschema – Systemstandard, Hell oder Dunkel, Editor für Regeln – Standard Notepad++, KI-Stufen,
  Ollama-Timeout, Entladen und Autostart, OpenRouter-Key, Claude Desktop) und **Über**.

Alle Aktionen laufen über `profilekit.exe`; die Ausgabe erscheint im Protokoll unten (mit
„Kopieren“; Höhe mit dem Griff am oberen Rand ziehbar, Vollbild-Schalter für das ganze Fenster),
laufende Kennzahlen in der Statuszeile. Ohne Administratorrechte bietet die
Oberfläche einen Neustart als Administrator an. Fensterposition und -größe bleiben erhalten.

<table>
  <tr>
    <td width="50%"><a href="docs/screenshots/de/overview.png"><img src="docs/screenshots/de/overview.png" alt="Übersicht"></a><br><sub>Übersicht</sub></td>
    <td width="50%"><a href="docs/screenshots/de/apply.png"><img src="docs/screenshots/de/apply.png" alt="Profil anwenden"></a><br><sub>Profil anwenden</sub></td>
  </tr>
  <tr>
    <td width="50%"><a href="docs/screenshots/de/learn.png"><img src="docs/screenshots/de/learn.png" alt="Lernmodus"></a><br><sub>Lernmodus</sub></td>
    <td width="50%"><a href="docs/screenshots/de/ai.png"><img src="docs/screenshots/de/ai.png" alt="KI-Suche"></a><br><sub>KI-Suche</sub></td>
  </tr>
</table>

## Download

Unter [Releases](https://github.com/dmatrix68-boop/Win-ProfileKit/releases/latest):

| Datei | Inhalt |
|---|---|
| `Win-ProfileKit-<version>-win-x64.zip` | **Empfohlen.** Oberfläche + CLI, self-contained – entpacken, `profilekit-gui.exe` starten, keine Installation nötig. |
| `Win-ProfileKit-<version>-win-x64-light.zip` | **Light**: deutlich kleiner, ohne Runtimes. Nutzt die installierte .NET-11-Runtime und Windows App Runtime (WinUI 3). `profilekit-gui.exe` prüft beide, installiert Fehlendes (offizielle Microsoft-Installer, Signatur wird geprüft; für .NET sind Adminrechte nötig) und startet die Oberfläche. |
| `profilekit-cli-<version>-win-x64.zip` | Nur `profilekit.exe` + Regelkatalog, self-contained – für den OEM-Lauf. |
| `SHA256SUMS.txt` | Prüfsummen. |

Im entpackten Ordner liegen nur `profilekit-gui.exe` (kleiner Starter), `profilekit.exe` (CLI),
`rules\` (Regelkatalog), `app\` (die eigentliche Oberfläche mit allen Abhängigkeiten) und `7-Zip\`
(7-Zip zum Lesen und Schreiben von `.pkprofile` im 7z-Format, auch im CLI-Paket).

Für Skripte (Light-Paket): `powershell -ExecutionPolicy Bypass -File app\Install-DotNetRuntime.ps1 [-CheckOnly]`
und `… app\Install-WindowsAppRuntime.ps1 [-CheckOnly]` (Exitcode 0 = Runtime vorhanden/installiert,
2 = fehlt bei `-CheckOnly`, 1 = Fehler).

## Beispiele

```bat
:: Profil vom aktuellen Benutzer erfassen
profilekit capture --out \\nas\profile\Dev --name Dev --modules notepadplusplus,7zip,windows.*

:: alle installierten Programme mit Regel erfassen, nur als Archiv (Dev.pkprofile)
profilekit capture --out D:\Profile\Dev --name Dev --installed --modules windows.* --zip-only

:: dasselbe mit 7-Zip in maximaler Kompression (7z/LZMA2) – Anwenden liest es genauso
profilekit capture --out D:\Profile\Dev --name Dev --installed --modules windows.* --zip-only --7z

:: auf einen neuen Testbenutzer anwenden, fehlende Programme installieren (als Administrator)
profilekit apply --profile \\nas\profile\Dev --create-user test1 --admin --install

:: Umzug über eine Netzwerkfreigabe – auf dem alten Rechner (direkt von der Freigabe gestartet):
\\nas\tools\profilekit.exe collect --out \\nas\profile
:: … auf dem neuen Rechner: abgleichen, dann Fehlendes installieren oder nur Vorhandenes konfigurieren
profilekit compare --profile \\nas\profile\ALT-PC_max
profilekit apply --profile \\nas\profile\ALT-PC_max --current-user --install
profilekit apply --profile \\nas\profile\ALT-PC_max --current-user --installed-only

:: vom neuen Rechner aus den alten über das Netzwerk lesen (max dort abgemeldet, als Administrator)
profilekit remote users --remote \\ALT-PC
profilekit collect --remote \\ALT-PC --user max --out D:\Profile

:: aus der VHDX einer heruntergefahrenen Hyper-V-VM (als Administrator)
profilekit vhdx users --vhdx "D:\Hyper-V\Test-VM\Virtual Hard Disks\Test-VM.vhdx"
profilekit collect --vhdx "D:\Hyper-V\Test-VM\Virtual Hard Disks\Test-VM.vhdx" --user test1 --out \\nas\profile

:: zwei Profile zu einem Archiv zusammenführen (bei doppelten Modulen gewinnt das spätere Profil)
profilekit merge D:\Profile\Anna.pkprofile D:\Profile\Windows-Basis.pkprofile --out D:\Profile\Team --zip-only

:: Profil bearbeiten: ein Modul entfernen, zwei Module vom Benutzer laut Profil neu erfassen
profilekit profile delete --profile D:\Profile\Anna --modules winrar
profilekit profile update --profile D:\Profile\Anna --modules notepadplusplus,windows.mouse

:: Backup-Job: montags und freitags um 20 Uhr sichern, die neuesten 10 Versionen behalten
profilekit backup create --name Anna --modules "windows.*,notepadplusplus" --out \\nas\backup\Anna --keep 10 --schedule weekly --days mon,fri --at 20:00
profilekit backup list

:: im OEM-Lauf (Phase 2, Benutzerkontext)
profilekit apply --profile C:\Install\ProfileKit\Profiles\Dev.pkprofile --current-user --install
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
profilekit ai discover --from-oemproj MusterPC2.oemproj.json --only wiztree,ditto

:: mit einer bestimmten KI (claude-code, codex, copilot, ollama, openrouter)
profilekit ai discover --app WizTree --provider ollama --model qwen4-profilekit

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

**Variante mit Qwen4 (`qwen4-profilekit`):** `qwen4:35b-a3b` ist ein MoE-Modell (35 B Parameter, davon
etwa 3 B je Token aktiv) in Q4_K_M mit ca. 36 GB plus 0,9 GB Bild-Projektor – auf einer GPU mit 24 GB liegt
also ein Teil im Arbeitsspeicher. Es braucht Ollama 0.40.21 oder neuer.

Datei `Modelfile`:

```
FROM qwen4:35b-a3b
PARAMETER num_ctx 32768
PARAMETER draft_num_predict 0
```

```bat
ollama pull qwen4:35b-a3b
ollama create qwen4-profilekit -f Modelfile
```

`num_ctx 32768` legt den Kontext auf 32K fest, `draft_num_predict 0` schaltet die Entwurfs-Token ab (das
Basismodell gibt 4 vor). Gemessen auf einer RTX 4090 war die Ausgabe mit `draft_num_predict 2` um 25–40 %
langsamer (76–98 statt 110–137 Token/s bei JSON, Text und Code); die Entwurfsschicht legte zudem rund
14 GiB zusätzlich in den Arbeitsspeicher. Die übrigen Werte übernimmt die Variante unverändert vom Basismodell:
`temperature 1`, `top_k 20`, `top_p 0.95`, `min_p 0`, `repeat_penalty 1`, `presence_penalty 0`. Auswahl in
der Oberfläche oder mit `--model qwen4-profilekit`.

**Timeout:** Ein einzelner Modellaufruf darf standardmäßig 300 s dauern. Für große Modelle mit viel
Kontext unter *Einstellungen → Ollama-Timeout* erhöhen oder
`profilekit ai config --ollama-timeout 900` (0 = unbegrenzt).

**Grafikspeicher:** Vor einem Lauf mit Ollama zeigt `ai discover`, wie viel Grafikspeicher frei ist und
welche anderen Programme mehr als 512 MiB davon belegen – wer kann, schließt sie; ein Modell, das Teile in
den Arbeitsspeicher legen muss, wird deutlich langsamer. Win-ProfileKit zeigt sie nur an und beendet keine
Programme. Nach dem Lauf wird das Modell sofort entladen, statt es `OLLAMA_KEEP_ALIVE` lang (Standard
5 Minuten) zu halten; abschalten unter *Einstellungen* oder mit `profilekit ai config --ollama-unload off`,
für einen Lauf mit `--keep-loaded`. `profilekit ai unload` (*Einstellungen → Grafikspeicher freigeben*)
entlädt alle Modelle auf einmal.

**Ollama bei Bedarf starten:** Mit *Einstellungen → Ollama beim Start von ProfileKit starten* (oder
`profilekit ai config --ollama-autostart on`) startet Win-ProfileKit den lokalen Ollama-Server im Hintergrund
(`ollama serve`, ohne Fenster), wenn er nicht antwortet – beim Start der Oberfläche und vor `ai discover`
mit Ollama. Läuft Ollama schon, passiert nichts. Das geht nur für eine Adresse auf diesem Rechner; einen
anderen Port bekommt der Server als `OLLAMA_HOST`. `profilekit ai start` (*Einstellungen → Ollama starten*)
macht dasselbe einmalig. Der Server läuft nach dem Schließen von Win-ProfileKit weiter.

## OEM-Skriptgenerator

Im [OEM-script-gen](https://github.com/dmatrix68-boop/OEM-script-gen) werden `profilekit.exe` (aus
dem CLI-Paket) und `.pkprofile`-Dateien auf der Seite *Profile* hinzugefügt. Der Generator wendet
die Windows-Module in Phase 1 auf das Default-Profil an und die Profile in Phase 2 auf den Benutzer
der ersten Anmeldung oder einen festen Benutzer – auch auf Konten aus der `autounattend.xml`, die
sich noch nie angemeldet haben. Für `.pkprofile` im 7z-Format muss der Ordner `7-Zip\` aus dem
CLI-Paket neben `profilekit.exe` liegen; ohne ihn ZIP-Profile verwenden.

## Bauen

.NET 11 SDK, Windows 11 x64:

```bat
dotnet build ProfileKit.sln -c Release
dotnet test tests\ProfileKit.Core.Tests
dotnet publish src\ProfileKit.Cli -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o artifacts\profilekit
```

Die Oberfläche (`src/ProfileKit.App`) ist nicht in `ProfileKit.sln` und baut nur unter Windows. In
Visual Studio 2026 (Workload „.NET-Desktopentwicklung“ oder „Entwicklung von WinUI-Anwendungen“,
Windows SDK 10.0.22621) `ProfileKit.VS.slnx` öffnen: Sie enthält alle Projekte einschließlich
Oberfläche und Starter, F5 startet die Oberfläche. Ein lokaler Build legt eine self-contained
`profilekit.exe` neben die Oberfläche, weil diese ihre Aktionen über die CLI ausführt. Die
Version kommt aus dem letzten Git-Tag `vX.Y.Z` (`Directory.Build.targets`; mit Commits nach dem Tag
oder lokalen Änderungen zeigt die Über-Seite z. B. `1.7.0+3.g69c320a.dirty`); Releases übergeben
`-p:Version=<Tag>`. Die
CI baut auf `windows-latest`, führt die Unit-Tests, einen Integrationstest (`tools/smoke-test.ps1`:
Benutzer anlegen, Offline-Hive, Default-Profil, VHDX, Netzwerkquelle) und Starttests der Oberfläche
aus. Ein Tag `v*` startet `release.yml`, das die Release-Pakete baut, testet und als GitHub-Release
veröffentlicht. Dieselben Pakete baut `pwsh tools\build-release.ps1` lokal (in den Ordner
`dist` im Repo-Root, von Git ignoriert; die CI hängt ihn an jeden Lauf als Artefakt
`Win-ProfileKit-dist`; Version aus dem Git-Tag oder `-Version 1.7.1`; mit Unit- und Starttests der
Oberfläche, den systemverändernden Integrationstest nur mit `-Smoke`). Das Programmsymbol liegt als SVG in `assets/icon/`; `node tools/make-icon.js`
erzeugt daraus die `.ico`. `tools/readme-screenshots.ps1` (als Administrator ausführen) nimmt die
Screenshots in `docs/screenshots/` auf und ersetzt Benutzer- und Rechnernamen durch Beispielnamen.

## Grenzen

Passwörter, DPAPI-geschützte Daten und Lizenzaktivierungen werden nicht übertragen
(Ausnahme: Keyfiles wie `rarreg.key`). Startmenü-Layout und Taskleisten-Pins sind nicht
enthalten. Bei einer Netzwerkquelle fehlen maschinenweite Werte, solange Windows dort läuft.
Details: [SPEC.md](SPEC.md), Abschnitt 8.

## Lizenz

[Apache License 2.0](LICENSE) · © Dirk Müller

Die Release-Pakete enthalten [7-Zip](https://www.7-zip.org) (`7z.exe`, `7z.dll`) von Igor Pavlov
unter der GNU LGPL mit unRAR-Einschränkung; Lizenztext in `7-Zip\License.txt`.
