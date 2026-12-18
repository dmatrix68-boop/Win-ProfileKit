# Win-ProfileKit – Spezifikation

Stand: 2026-12-11 · Status: verbindliche Grundlage für die Umsetzung

## 1. Zweck

Win-ProfileKit erfasst die Einstellungen installierter Programme und die Windows-
Einstellungen eines **Referenzbenutzers**, speichert sie als wiederverwendbare
**Module** und **Profile** und wendet sie auf **beliebige Benutzer** an – auf dem
selben oder einem anderen Rechner, interaktiv oder unbeaufsichtigt im OEM-Skriptlauf.

Hauptanwendungsfall des Autors: Auf Installations-VMs (Hyper-V) werden Testbenutzer
angelegt, und jeder bekommt ein eigenes, **bereits konfiguriertes** Software-Set.

Unterschied zu PC-Umzugstools (PCmover, USMT u. a.): Welche Dateien und Registry-
Schlüssel zu einem Programm gehören, steht nicht in einer festen Tabelle, sondern wird
**dynamisch ermittelt** – durch einen KI-Agenten, durch einen Lernmodus (Vorher/Nachher-
Vergleich) und durch einen mitgelieferten, wachsenden Regelkatalog.

## 2. Rahmenbedingungen

| Punkt | Festlegung |
|---|---|
| Einsatz | rein privat, Einzelplatz und eigene VMs |
| Betriebssystem | ausschließlich Windows 11, x64 |
| Virtualisierung | Hyper-V (VHDX) |
| Software-Quelle | winget (kleine Tools, alle per winget installierbar) |
| Benutzer | Wechsel Benutzer → Benutzer ist der Normalfall; Zielbenutzer existiert meist schon, kann optional angelegt werden |
| Lizenzen | werden neu eingegeben. **Ausnahme:** Keyfiles im Konfigurations- oder Programmordner (z. B. WinRAR `rarreg.key`) werden mitkopiert |
| Passwörter / DPAPI-Daten | werden nicht migriert (an Benutzer und Maschine gebunden) |
| Transport | Exportordner/-datei, lokal oder auf Netzwerkfreigabe |
| Sprache | Oberfläche und CLI Deutsch/Englisch, umschaltbar; Standard = Systemsprache |
| Farbschema | Oberfläche: Systemstandard, Hell oder Dunkel (Einstellungen); wirkt sofort, gespeichert in `ui.json` |
| Portable Programme | nicht im Umfang |

## 3. Begriffe und Datenmodell

```
Regel (Rule)        Was gehört zu Programm X?  → Dateien, Registry, Keyfiles, Ausschlüsse
Modul (Module)      Regel + erfasste Daten eines Programms bzw. eines Windows-Bereichs
Profil (Profile)    Benannte Auswahl von Modulen, z. B. "Testuser-Dev"
Anwenden (Apply)    Profil → Zielbenutzer (ggf. vorher winget-Installation)
```

### 3.1 Pfad-Token

Pfade werden **nie absolut** gespeichert, sondern mit Token, damit sie bei jedem
Benutzer und Rechner passen:

| Token | Beispiel (Benutzer `max`) |
|---|---|
| `%USERPROFILE%` | `C:\Users\max` |
| `%APPDATA%` | `C:\Users\max\AppData\Roaming` |
| `%LOCALAPPDATA%` | `C:\Users\max\AppData\Local` |
| `%LOCALAPPDATALOW%` | `C:\Users\max\AppData\LocalLow` |
| `%PROGRAMDATA%` | `C:\ProgramData` |
| `%PROGRAMFILES%` | `C:\Program Files` |
| `%PROGRAMFILES(X86)%` | `C:\Program Files (x86)` |

Ordnerumleitung (z. B. Dokumente auf OneDrive) wird in Version 1 nicht aufgelöst.

### 3.2 Inhalte umschreiben

Konfigurationsdateien und Registry-Strings enthalten oft absolute Pfade des alten
Benutzers. Beim Anwenden ersetzt der Core den Profilpfad der Quelle durch den des Ziels,
in allen üblichen Schreibweisen:

* `C:\Users\alt` · `C:\\Users\\alt` (JSON, escaped) · `C:/Users/alt` · `file:///C:/Users/alt`
* nur an Pfadgrenzen (`C:\Users\alt2` wird **nicht** getroffen), Groß-/Kleinschreibung egal
* Kodierung bleibt erhalten (UTF-8 mit/ohne BOM, UTF-16 LE/BE, sonst byte-treu)
* Binärdateien (NUL-Bytes) werden nicht verändert

### 3.3 Zugangsdaten in Konfigurationsdateien

Manche Programme legen Zugangsdaten in derselben Datei ab wie ihre Einstellungen (z. B.
`SMTPPassword` in `aida64.ini`, DPAPI-verschlüsselte Tokens in DeepLs `settings.json`). Solche
Dateien werden übernommen, die betroffenen Einträge aber **beim Erfassen** entfernt – sie landen
nie im Profil. Die Regel nennt sie im Feld `redact`:

```json
"redact": [
  { "file": "aida64.ini",    "ini":  [ "SMTPUser", "SMTPPassword" ] },
  { "file": "settings.json", "json": [ "Configuration.User.UserData", "**.*Protected" ] }
]
```

`file` ist ein Glob relativ zum Dateieintrag; `ini` nennt Schlüssel (optional `Abschnitt.Schlüssel`),
`json` Pfade mit Punkt (`**.Name` = in jeder Tiefe, Name als Glob), `xml` XPath-Ausdrücke
(z. B. `//setting[@name='RecentFindThats']`, `//proxy/@password`; auch für XML-artige Dateien mit
mehreren Wurzelelementen).

**Fail closed:** Lässt sich eine Datei, für die eine `redact`-Regel gilt, nicht lesen (kein gültiges
JSON/XML, Binärdatei), wird sie **nicht** ins Profil übernommen und es gibt eine Warnung. `propose_rule`
wendet `redact` probehalber auf die echten Dateien an und lehnt Vorschläge ab, bei denen das scheitert. Kodierung und BOM bleiben
erhalten; Binärdateien werden nicht verändert. Die Zahl entfernter Einträge steht je Modul im
Manifest (`redactedEntries`).

### 3.4 Paketformat

Ein Profil ist ein **Ordner** (gut auf Freigaben, diff-bar) und optional ein
**Archiv** `<Name>.pkprofile` mit identischem Inhalt: ZIP (Standard) oder mit `--7z` 7z
(7-Zip, LZMA2, `-mx9`, Solid-Archiv – meist deutlich kleiner, aber langsamer). Das Format wird beim Lesen
an den ersten Bytes erkannt; alle Befehle, die ein `.pkprofile` lesen (`apply`, `info`, `compare`, `merge`,
GUI), können beide. Einträge mit absolutem Pfad oder `..` werden in beiden Formaten abgewiesen.
7z wird über das Kommandozeilenprogramm von 7-Zip (`7z.exe` mit `7z.dll`) gelesen und geschrieben. Es
liegt den Release-Paketen im Ordner `7-Zip\` neben `profilekit.exe` bei (LGPL, `License.txt`); fehlt es dort,
wird ein installiertes 7-Zip oder eines im Suchpfad verwendet. Ohne 7-Zip sind nur ZIP-Profile möglich.

```
Testuser-Dev/
├─ profile.json                    Manifest (Schema-Version, Name, Quelle, Modulliste)
├─ modules/
│  ├─ notepadplusplus/
│  │  ├─ module.json               Regel inkl. winget-ID
│  │  ├─ registry.json             erfasste Registry-Werte
│  │  └─ files/APPDATA/Notepad++/config.xml
│  └─ windows.mouse/ …
└─ LIESMICH.txt / README.txt
```

`profile.json` enthält u. a. `schemaVersion`, `name`, `createdUtc`, `updatedUtc` (nur nach Änderung im
Profil-Editor, 4.13), `toolVersion`,
`source` (Rechner, Benutzer, SID, Profilpfad) und `modules[]`. Ein Moduleintrag kann eine
eigene `source` tragen (nach dem Zusammenführen, 4.10); beim Anwenden werden die Pfade dieses
Moduls dann vom Profilpfad dieser Quelle umgeschrieben, sonst gilt die `source` des Profils.
Registry-Schlüssel werden mit Wurzel `HKCU\…` bzw. `HKLM\…` gespeichert; `HKCU`
bedeutet immer „Hive des Zielbenutzers“.

Keyfiles sind in der Regel als `kind: "keyfile"` markiert. Die Oberfläche weist darauf
hin, dass das Profil damit Lizenzdaten enthält. Eine Verschlüsselung des Pakets ist
für Version 1 nicht vorgesehen (privater Einsatz), das Format lässt sie später zu.

## 4. Funktionen

### 4.1 Inventar
* Installierte Software über `winget export --include-versions` (JSON, gleiches Format,
  das der OEM-Skriptgenerator importiert).
* Ergänzend Uninstall-Schlüssel (HKLM/HKCU) für Programme ohne winget-Zuordnung.
* Abgleich mit dem Regelkatalog: Für welche Programme gibt es schon Regeln?

### 4.2 Erfassen (Capture)
* Quelle wählen (siehe 4.6), Programme und Windows-Bereiche auswählen.
* Dateien und Registry gemäß Regel einsammeln, Ausschlüsse (Caches, Logs, Sperrdateien)
  beachten, Größe anzeigen.
* Ergebnis: Module, zu einem Profil zusammengestellt.

### 4.3 Anwenden (Apply)
* Ziel: **aktueller Benutzer**, **anderer vorhandener Benutzer** (Offline-Hive),
  **Default-Profil** (gilt für alle künftig angelegten Benutzer) oder **neuer Benutzer**
  (wird lokal angelegt, Profil wird sofort erzeugt).
* Plan vor Ausführung: je Modul *installieren + konfigurieren*, *nur konfigurieren*
  (bereits installiert) oder *nicht installierbar*.
* Vor dem Überschreiben wird ein Backup im Zielbenutzer angelegt
  (`%LOCALAPPDATA%\Win-ProfileKit\Backups\<Zeitstempel>`).
* Trockenlauf (`--dry-run`) zeigt alle Änderungen ohne sie auszuführen.
* Dateien, die beim Ziel schon denselben Inhalt haben (nach dem Umschreiben der Pfade), werden
  übersprungen – auch wenn sie gerade in Benutzung sind (z. B. geladene Schriftarten).
* Nach dem Anwenden für den angemeldeten Benutzer: Einstellungen live aktivieren
  (`SystemParametersInfo`, `WM_SETTINGCHANGE`), wo möglich.

### 4.4 Benutzer anlegen
* Lokales Konto anlegen (Name, Kennwort, optional Administrator).
* Profil (Ordner + `NTUSER.DAT`) sofort aus dem Default-Profil erzeugen, damit das
  Profil ohne vorherige Anmeldung angewendet werden kann.

### 4.5 Windows-Einstellungen
Als eigene Module im Katalog (`rules/windows/`), z. B.:

| Modul | Inhalt |
|---|---|
| `windows.theme` | Hell/Dunkel für Apps und System, Transparenz, Akzentfarbe (auch automatisch) |
| `windows.wallpaper` | Hintergrundbild samt Kopie (`TranscodedWallpaper`), Anpassung, Volltonfarbe |
| `windows.designs` | Eigene `.theme`-Dateien, Desktopsymbole, Soundschema |
| `windows.lighting` | Dynamische Beleuchtung (ohne gerätebezogene Daten) |
| `windows.lockscreen` | Windows-Blickpunkt, Tipps auf dem Sperrbildschirm |
| `windows.textinput` | Bildschirmtastatur, Spracheingabe |
| `windows.start` | Layout, Empfehlungen, zuletzt verwendet, Ordner neben Ein/Aus, Smartphone-Bereich |
| `windows.fonts` | Für den Benutzer installierte Schriftarten |
| `windows.deviceusage` | Geräteverwendung (Spiele, Familie, Kreativität …) |
| `windows.contextmenu` | Kontextmenü: Dateiaktionen, App-Erweiterungen ein/aus, Untermenü, klassisches Kontextmenü |
| `windows.privacy` | Datenschutz: Werbe-ID, Sprachliste für Websites, vorgeschlagene Inhalte, Tipps, Willkommensseite, Online-Spracherkennung, Websuche im Start |
| `windows.keyboard` | NumLock beim Anmelden, Verzögerung/Wiederholrate, Druck-Taste, Einrastfunktion, Statustasten, Anschlagverzögerung |
| `windows.gaming` | Spieleaufzeichnung und Aufnahmeeinstellungen, Game Bar, Spielmodus |
| `windows.mouse` | Zeigergeschwindigkeit, Beschleunigung, Doppelklick, primäre Taste, Mausrad (Zeilen, inaktive Fenster, Richtung) |
| `windows.cursor` | Zeigerart, -farbe und -größe, Zeigerbilder/Schemata, Mausanzeige mit Strg, Zeigerpfade, Zeigerschatten, Touch-Anzeige |
| `windows.clipboard` | Zwischenablageverlauf (Win+V) |
| `windows.explorer` | Dateiendungen, versteckte Dateien, Startordner, voller Pfad in der Titelleiste, Katalog/Start/OneDrive im Navigationsbereich, OneDrive-Hinweise |
| `windows.taskbar` | Ausrichtung, Suche, Widgets, Gruppieren, mehrere Bildschirme, Badges, Uhr mit Sekunden, „Task beenden“, automatisch ausblenden |

Startmenü-Layout und Taskleisten-Pins (Binärblobs) sind ausdrücklich **nicht** in
Version 1. Live-Aktivierung über `postApply`-Hinweise der Module.

Manche Schalter teilen sich einen Wert mit vielen anderen (z. B. `UserPreferencesMask`). Ein
Registry-Eintrag der Regel kann deshalb mit `bits` auf einzelne Bits beschränkt werden (genau ein
Wert in `values`, Binär- oder DWORD-Wert; Bit 0 = niedrigstes Bit des ersten Bytes):

```json
{ "key": "HKCU\\Control Panel\\Desktop", "values": [ "UserPreferencesMask" ], "bits": [ 13, 14 ] }
```

Erfasst wird der ganze Wert; beim Anwenden werden nur die genannten Bits in den vorhandenen Wert
des Ziels übernommen. Fehlt der Wert beim Ziel, wird er vollständig geschrieben.

### 4.6 Quellen
1. **Lokal** – Tool läuft auf dem Quellrechner.
2. **Sammler über Freigabe** ✅ – `profilekit.exe collect --out \\server\freigabe` wird auf dem
   Quellrechner direkt von der Freigabe gestartet (keine Installation) und schreibt nach
   `<Freigabe>\<Rechner>_<Benutzer>`: ein Profil mit allen installierten Programmen, für die es eine
   Regel gibt (Abgleich per winget-ID, sonst Programmname aus „Apps & Features“), plus
   Windows-Module, dazu `inventory.json` (winget-Pakete und Uninstall-Einträge) und
   `winget-export.json` (für den OEM-Skriptgenerator oder `ai discover --from-winget`). Am Ende
   listet der Sammler installierte Programme ohne Regel.
   Am neuen Rechner zeigt `profilekit compare --profile …` je Modul: installiert / per winget
   installierbar / fehlt. Danach entweder **Quelle bestimmt** (`apply --install`: Fehlendes
   installieren, alles konfigurieren) oder **Ziel bestimmt** (`apply --installed-only`: nur
   Einstellungen für Programme, die dort schon installiert sind).
3. **Offline-Datenträger** ✅ – VHDX/AVHDX/VHD einer heruntergefahrenen Hyper-V-VM:
   `profilekit vhdx users --vhdx <Datei>` zeigt die Benutzer, `collect`/`capture` lesen mit
   `--vhdx <Datei> [--user <Name>]` aus dem Image. Ablauf:
   * Einbinden **schreibgeschützt** über `Mount-DiskImage` (kein Hyper-V-Modul nötig, Adminrechte);
     war das Image schon eingebunden, bleibt es das danach auch.
   * Eingebunden wird **ohne Laufwerksbuchstaben**; danach bekommt die Windows-Partition den ersten
     freien Buchstaben ab `D:`. Als belegt gelten auch Netz- und `subst`-Laufwerke aller
     Anmeldesitzungen (die erhöhte Sitzung sieht die der normalen nicht) sowie von Windows gemerkte
     Buchstaben gerade nicht angeschlossener Datenträger (nur, wenn sonst keiner frei ist). Ist kein
     Buchstabe frei, wird über den Volume-Pfad (`\\?\Volume{…}\`) gelesen. Beim Trennen wird der
     Buchstabe wieder entfernt.
   * Hives (`SOFTWARE`, `NTUSER.DAT`, `UsrClass.dat` samt `.LOG1/.LOG2`) werden in einen temporären
     Ordner kopiert und von dort geladen – von schreibgeschützten Datenträgern lassen sie sich nicht laden.
   * Benutzer aus der `ProfileList` des Images (echte Profilpfade) bzw. `\Users\*` mit `NTUSER.DAT`.
   * Dateien werden vom eingebundenen Datenträger gelesen; im Manifest steht der Profilpfad **im
     Image-Windows** (`C:\Users\…`), damit das Umschreiben beim Anwenden stimmt.
   * `HKLM\SOFTWARE\…` kommt aus dem SOFTWARE-Hive des Images, nicht vom Host.
   * Inventar aus den Uninstall-Einträgen des Images (winget ist offline nicht verfügbar).
   * Rechnername = Dateiname der VHDX ohne Prüfpunkt-GUID. Hat die VM Prüfpunkte, warnt das Tool:
     den aktuellen Stand enthält die neueste `.avhdx`.
   * Läuft die VM noch (Datei gesperrt), bricht das Einbinden mit Hinweis ab.
4. **Netzwerk (anderer, laufender Rechner)** ✅ – `profilekit remote users --remote \\PC` zeigt die
   Benutzer, `collect`/`capture` lesen mit `--remote \\PC [--user <Name>]` (auch `\\PC\C$`, `\\PC\C$\Users`
   oder ein lokaler Pfad auf ein Windows-Laufwerk). Gleicher Ablauf wie beim Offline-Datenträger, nur ohne
   Einbinden:
   * Adminrechte hier und Zugriff auf die Administratorfreigabe `C$` dort.
   * `NTUSER.DAT` wird kopiert und geladen – das geht nur, solange der Benutzer dort **abgemeldet** ist;
     sonst Abbruch mit Hinweis.
   * Der SOFTWARE-Hive ist auf einem laufenden Rechner gesperrt: Dann gibt es **keine** HKLM-Werte und
     keine Programmliste aus „Apps & Features“ (Warnung). HKLM wird in dem Fall nie vom eigenen Rechner
     gelesen; der Sammler erfasst dann die Programme, zu denen der Benutzer Einstellungen hat.
   * Rechnername aus dem Pfad (`\\PC\…`).
5. **Oberfläche**: Auf „Erfassen“ genau eine Quelle wählen – *Dieser PC*, *VHDX-Image* oder *Netzwerk*.
   Bei VHDX/Netzwerk liest „Verbinden“ die Benutzer der Quelle; die Benutzerauswahl zeigt immer nur
   Benutzer der gewählten Quelle, die Programmliste wird für den gewählten Benutzer geprüft.

### 4.7 Regelermittlung
Drei Wege, alle erzeugen dasselbe Regelformat (`module.json`):

1. **Katalog** – mitgelieferte Regeln in `rules/`, per winget-ID zugeordnet.
2. **Lernmodus** – Momentaufnahme von HKCU und den AppData-Ordnern, Benutzer ändert
   Einstellungen, zweite Momentaufnahme, Differenz → Regelvorschlag.
   * Beobachtet: `%APPDATA%`, `%LOCALAPPDATA%`, `%LOCALAPPDATALOW%`, Dateien und Punkt-Ordner
     direkt in `%USERPROFILE%`, `HKCU\Software`, `HKCU\Control Panel`; mit `--machine` zusätzlich
     Programmordner, `%PROGRAMDATA%` und `HKLM\SOFTWARE`.
   * Der Snapshot speichert nur Größe/Zeitstempel und einen Hash der Registry-Daten, keine Inhalte.
   * Bekanntes Rauschen (Temp, Caches, Logs, UserAssist, MRU-Listen, CloudStore …) wird ignoriert;
     eigene Ausschlüsse mit `--exclude`.
   * Vorschlag: geänderte Dateien werden je Programm zum gemeinsamen Ordner zusammengefasst
     (mindestens Hersteller-Ebene); Herstellerschlüssel werden als ganzer Schlüssel übernommen,
     gemeinsam genutzte Windows-Schlüssel (`Control Panel`, `Software\Microsoft\Windows` …) nur mit
     den geänderten Werten. Gelöschte Einträge erzeugen keine Regel.
   * Die Regel landet in `%LOCALAPPDATA%\Win-ProfileKit\rules` und ist sofort Teil des Katalogs.
3. **KI-Agent** – sucht Speicherorte, liest bei Bedarf Dateiinhalte, schlägt Regel vor.

**Grundsatz: Die KI schlägt vor, der Core prüft und führt aus.** Jeder Vorschlag wird
validiert (Pfade existieren, Größe, Ausschluss von Caches) und vom Benutzer bestätigt.
Bestätigte Regeln landen im lokalen Regelordner und können in den Katalog übernommen
werden.

### 4.8 KI-Anbindung (Reihenfolge der Stufen)

| Stufe | Wer steuert | Anbindung |
|---|---|---|
| 1a Desktop-App (Claude Desktop, ChatGPT, Microsoft Copilot u. a.) | die KI | Win-ProfileKit stellt einen **MCP-Server** (stdio) bereit und trägt sich nach Zustimmung in der App ein |
| 1b Agent über die Kommandozeile (Claude Code, Codex CLI, Copilot CLI) | Win-ProfileKit | Headless-Aufruf mit unserem MCP-Server |
| 2 Ollama | Win-ProfileKit | eigener Agenten-Ablauf mit Tool-Calling, `http://localhost:11434` |
| 3 OpenRouter | Win-ProfileKit | eigener Agenten-Ablauf, Modellliste live, kein Modell fest verdrahtet |

* Beim Start werden installierte KI-Anwendungen erkannt und die beste Stufe vorgeschlagen.
* Pfade und Dateiinhalte dürfen an die KI gehen. Bei OpenRouter steht in den
  Einstellungen und vor dem ersten Lauf deutlich, dass die Daten an OpenRouter und den
  Modellanbieter übertragen werden.
* API-Keys liegen in der Windows-Anmeldeinformationsverwaltung, nie im Klartext.

**MCP-Werkzeuge** (gemeinsam für alle Stufen, die Sicherheitsgrenze ist technisch):

| Werkzeug | Zweck |
|---|---|
| `list_installed_apps` | Inventar |
| `search_paths` | Suche nur in Benutzerprofil, ProgramData, Programmordnern und HKCU/HKLM\SOFTWARE |
| `inspect_file` | Metadaten, nach Bedarf Inhalt (Größenlimit) |
| `inspect_registry` | Werte eines Schlüssels |
| `get_rule` / `propose_rule` | vorhandene Regel lesen, neue Regel vorschlagen |

Der Agent kann keine Dateien schreiben, löschen oder Programme starten.

**Umsetzung (Phase 3):**

* Die Werkzeuge liegen im Core (`ProfileKit.Core.Agent`) und werden vom MCP-Server und vom eigenen
  Agenten-Ablauf gleichermaßen genutzt: `list_installed_apps`, `search_paths`, `list_directory`,
  `read_file`, `read_registry`, `get_rule`, `propose_rule`.
* `AccessGuard` erzwingt die Grenze technisch: nur Token-Orte (Profil, AppData, ProgramData,
  Programmordner) bzw. `HKCU\Software`, `HKCU\Control Panel`, `HKLM\SOFTWARE`; kein `..`, keine
  Pfade außerhalb. Inhalte von Zugangsdaten, Schlüsseln, Zertifikaten, Browser-Daten, DPAPI und
  Lizenzdateien werden nie herausgegeben, Registry-Werte mit Namen wie Password/Token/License/Serial
  werden geschwärzt. Dateiinhalte max. 128 KB je Aufruf.
* `propose_rule` prüft den Entwurf gegen den Rechner (Pfade/Schlüssel vorhanden, Größe, sensible
  Dateien) und legt ihn nur in `%LOCALAPPDATA%\Win-ProfileKit\proposals` ab. Erst
  `profilekit ai accept <id>` macht daraus eine Regel (`origin: Ai`).
* MCP-Server: `profilekit mcp` (stdio, JSON-RPC 2.0, Protokollversionen 2024-11-05 bis 2025-11-25),
  Werkzeuge mit `readOnlyHint`, Prompt `discover_settings`. `profilekit mcp install` trägt ihn in
  Claude Desktop ein (klassische und MSIX-Installation); `profilekit mcp config` gibt die
  Konfiguration für andere Clients aus (ChatGPT, Copilot, Codex, Cursor … – dort manuell eintragen).
* Stufe 1b: `claude -p` mit eigener MCP-Konfiguration (`--strict-mcp-config`); erlaubt sind nur die
  Win-ProfileKit-Werkzeuge sowie Websuche/-abruf, Shell und Dateiwerkzeuge von Claude Code sind gesperrt.
  Ebenso gesteuert werden **Codex CLI** (`codex exec`, Anmeldung mit dem ChatGPT-Konto; MCP-Server per `-c`,
  Sandbox `read-only` – die eingebaute Shell lässt sich bei Codex nicht abschalten, kann aber nichts
  verändern) und **GitHub Copilot CLI** (`copilot -p`, `--additional-mcp-config`, erlaubt nur die
  profilekit-Werkzeuge, `shell` und `write` gesperrt). Reihenfolge bei „auto“: Claude Code → Codex →
  Copilot → Ollama → OpenRouter. Arbeitsordner ist ein leerer Temp-Ordner; npm-Starter (`.cmd`) werden
  zu `node <skript>` aufgelöst, damit die Aufgabe nicht durch `cmd.exe` muss.
* Nicht steuerbar sind Desktop-Apps (ChatGPT-App, Microsoft-Copilot-App) und **Microsoft 365 Copilot**:
  Letzteres läuft in der Microsoft-Cloud, bietet keine lokale Kommandozeile und bindet MCP-Server nur als
  aus dem Internet erreichbaren Dienst (Copilot Studio) ein – den lokalen, nur lesenden stdio-Server
  dafür ins Netz zu stellen, ist ausgeschlossen.
* Kennzahlen: Nach jedem Modellaufruf (Ollama, OpenRouter) Kontext- und Ausgabe-Token sowie ≈ Token/s
  (Ausgabe-Token geteilt durch die gemessene Antwortzeit, bei Ollama inkl. Einlesen des Kontexts); am Ende
  jedes Laufs eine Statistik (Modell-/Werkzeugaufrufe, Token, Cache, größter Kontext, Geschwindigkeit,
  Modellzeit, Gesamtdauer, Kosten), im Stapelmodus zusätzlich die Summe. Quellen: `usage` der Chat-API
  (OpenRouter mit `usage.include` für Kosten), Claude Code `--output-format stream-json`
  (Token, Kosten, API-Dauer), Codex `exec --json` (Token je Runde). Die Copilot CLI meldet ihren Verbrauch
  selbst als Text; dort nur die Dauer. Die Oberfläche zeigt die laufenden Werte in der Statuszeile
  (CLI-Zeilen `##status …`, nur mit `PROFILEKIT_STATUS=1`).
* Oberfläche: Die KI-Stufe wird auf der Seite „KI-Suche“ gewählt (mit Zustand je Stufe) und gilt sofort als
  Standard. „Plan anzeigen“ ist ein Trockenlauf und zeigt die Pakete als Liste, den Plan zusätzlich
  im Protokoll (dieselben Zeilen wie `ai discover --dry-run`); angekreuzte Programme
  gehen per `--only` in den Stapellauf (offene Vorschläge zusätzlich mit `--retry`).
* Stufen 2/3: eigener Agenten-Ablauf über die OpenAI-kompatible Chat-Completions-API
  (Ollama `…/v1`, OpenRouter), max. 30 Schritte (einstellbar), Timeout je Modellaufruf bei Ollama
  einstellbar (`ollamaTimeoutSeconds`, Standard 300 s, 0 = unbegrenzt; Oberfläche: Einstellungen,
  CLI: `ai config --ollama-timeout`), bei OpenRouter 5 Minuten, eine Erinnerung, falls das Modell
  ohne Vorschlag aufhört. Modelle werden live abgefragt (`profilekit ai models`), keines ist fest
  verdrahtet; OpenRouter-Modelle werden auf Tool-Unterstützung gefiltert.
* Ollama und Grafikspeicher: Vor einem Lauf mit Ollama zeigt `ai discover` den Grafikspeicher der größten
  Grafikkarte (belegt/frei, Anteil von Ollama) und nennt andere Programme ab 512 MiB; ab 1 GiB fremdem
  Verbrauch als Hinweis. Windows-Bestandteile (dwm, csrss, explorer …) und Ollama selbst zählen nicht.
  Nur Anzeige: profilekit beendet keine Programme. Nach dem Lauf entlädt profilekit das Modell über die
  native API (`/api/generate` mit `keep_alive: 0`), statt es `OLLAMA_KEEP_ALIVE` lang im Speicher zu lassen
  (`ollamaUnloadAfterRun`, Standard an; `ai config --ollama-unload on|off`, je Lauf `--keep-loaded`,
  Oberfläche: Einstellungen). `ai unload` entlädt alle geladenen Modelle, `ai status` zeigt sie samt
  Grafikspeicher.
* Ollama bei Bedarf starten (`ollamaAutoStart`, Standard aus; `ai config --ollama-autostart on|off`,
  Oberfläche: Einstellungen): Antwortet der Server nicht, startet profilekit beim Start der Oberfläche
  (im Hintergrund, ohne die Oberfläche aufzuhalten) und vor `ai discover` mit Ollama `ollama serve` ohne
  Fenster und wartet bis zu 30 s auf `/api/version`. Nur für lokale Adressen (localhost, 127.x, ::1); ein
  anderer Port geht als `OLLAMA_HOST` mit. Läuft schon ein Ollama-Prozess, wird nur gewartet. Gesucht wird
  `ollama.exe` über PATH, `%LOCALAPPDATA%\Programs\Ollama` und `%ProgramFiles%\Ollama`. Der Server läuft
  danach unabhängig weiter. `ai start [--wait <s>]` startet einmalig (Oberfläche: Einstellungen → Ollama starten).
* Stapelmodus: `ai discover --from-oemproj <Datei> | --from-winget <Datei> | --installed` untersucht
  nacheinander alle Pakete ohne Regel und ohne offenen Vorschlag. Übersprungen werden außerdem
  Pakete aus `rules/no-settings.list` (Laufzeitumgebungen, Konto-Apps), Pakete aus `rules/rejected.list`
  (geprüfte und abgelehnte KI-Vorschläge, Begründung als Kommentar je Zeile; der Plan zeigt sie mit Grund)
  und Modul-ID-Konflikte. Ein abgelehntes Programm lässt sich einzeln weiter mit `ai discover --app` untersuchen.
* Dauerhaft ignorieren (eigene Entscheidung „keine Einstellungen“): `ai ignore <winget-ID|Programm>`
  trägt das Programm in `%LOCALAPPDATA%\Win-ProfileKit\ignored.list` ein (Format wie `rejected.list`,
  Begründung mit Name und Datum) und verwirft offene Vorschläge dazu; `ai unignore` nimmt es wieder heraus,
  `ai ignore` ohne Argument zeigt die Liste. Die Liste gehört dem Benutzer, nicht dem Katalog; der
  Stapelmodus prüft sie direkt nach vorhandenen Regeln (Entscheidung „ignoriert“ mit Begründung).
  Oberfläche: „Dauerhaft ignorieren“ bei den Vorschlägen und im Trockenlauf (nach Rückfrage).
  Aus der OEM-Projektdatei werden nur `apps.items` gelesen; winget-IDs nur für Manager/Quelle winget.
  `--dry-run` zeigt nur den Plan, `--limit n` begrenzt die Anzahl, `--retry` wiederholt offene Vorschläge,
  `--only <id,…>` beschränkt den Lauf auf die genannten Module (Muster erlaubt).
* Einstellungen in `%LOCALAPPDATA%\Win-ProfileKit\ai.json`, OpenRouter-Key in der
  Windows-Anmeldeinformationsverwaltung (`Win-ProfileKit/OpenRouter`). Vor der ersten Nutzung von
  OpenRouter ist eine ausdrückliche Zustimmung nötig (`--accept-cloud`), widerrufbar.

### 4.9 Integration in den OEM-Skriptgenerator
Repository: `dmatrix68-boop/OEM-script-gen`.

* Neuer Importtyp „Win-ProfileKit-Profil“ (Ordner oder `.pkprofile`). Die winget-IDs des
  Profils werden in die Paketliste übernommen.
* Ablage im Medium: `$OEM$\$1\Install\ProfileKit\profilekit.exe` und
  `$OEM$\$1\Install\ProfileKit\Profiles\<Profil>\`.
* **Phase 1** (SYSTEM): Windows-Module ins Default-Profil
  (`profilekit apply --default-user --only windows.*`).
* **Phase 2** (Benutzerkontext, nach `Install-Apps.ps1`): neues Modul
  `Restore-Profile.ps1` ruft `profilekit apply --profile <Pfad> --current-user` auf.
* Erledigt-Marker unter `HKLM\SOFTWARE\OEM-Setup`, wie bei den übrigen Phasen.
* Konten aus der `autounattend.xml`, die sich noch nie angemeldet haben, haben noch kein Profil:
  `apply --user <Name>` erzeugt es dann selbst (wie `--create-user`), statt abzubrechen.
* Die CLI ist eine **self-contained Single-File-EXE** (keine .NET-Runtime auf dem
  frisch installierten System nötig) und arbeitet ohne Oberfläche und ohne Rückfragen.
  Exitcodes: `0` OK, `1` Fehler, `2` Teilerfolg, `3` ungültige Argumente.
* Releases (`release.yml`, Tag `v*`) enthalten zusätzlich ein kleineres **Light-Paket**
  (`…-light.zip`) für interaktive Nutzung: Es enthält keine Runtimes, sondern nutzt die installierte
  .NET-11-Runtime und die Windows App Runtime (WinUI 3, Kanal und Mindestversion in
  `app\windowsappruntime.json`, beim Veröffentlichen aus dem Windows App SDK übernommen).
  `tools/Install-DotNetRuntime.ps1` und `tools/Install-WindowsAppRuntime.ps1` prüfen und installieren
  sie bei Bedarf (offizielle Microsoft-Installer, Signatur geprüft; .NET braucht Adminrechte, die
  Windows App Runtime nicht). Für den OEM-Lauf bleibt das self-contained Paket maßgeblich.
* Paket-Layout: Im Root liegen nur `profilekit-gui.exe`, `profilekit.exe` und `rules\`; die
  Oberfläche liegt mit allen Abhängigkeiten in `app\`. `profilekit-gui.exe` im Root ist ein
  kleiner Starter (`src/ProfileKit.Launcher`, .NET Framework 4.8, in Windows enthalten), der im
  Light-Paket die Runtimes prüft, sie bei Bedarf über `app\Install-DotNetRuntime.ps1` bzw.
  `app\Install-WindowsAppRuntime.ps1` installiert und `app\profilekit-gui.exe` startet. Die
  Oberfläche sucht `profilekit.exe` und `rules\` neben sich oder eine Ebene darüber.

### 4.10 Profile zusammenführen
* Mehrere Profile (Ordner oder `.pkprofile`, mindestens zwei) werden zu einem neuen Profil
  vereinigt (`profilekit merge`, GUI-Seite *Tools*). Die Eingänge bleiben unverändert.
* Kommt ein Modul in mehreren Eingängen vor, wird es vollständig aus **einem** Eingang
  übernommen – standardmäßig aus dem späteren, mit `--prefer-first` aus dem früheren. Dateien
  und Registry-Werte verschiedener Eingänge werden innerhalb eines Moduls nicht gemischt.
  Jeder solche Konflikt wird gemeldet.
* Module lassen sich je Eingang abwählen (`--skip <Modul>[@<Nr.>],…`, Muster mit `*` erlaubt; ohne
  `@<Nr.>` in allen Eingängen, Nr. = Position des Eingangs ab 1). Ein abgewähltes Modul zählt für
  Konflikte nicht mit; ist es in keinem Eingang mehr gewählt, fehlt es im Ergebnis (wird gemeldet).
  Bleibt kein Modul übrig, bricht `merge` ab. GUI: Jedes Profil lässt sich aufklappen und zeigt seine
  Module mit Häkchen sowie „Alle“/„Keine“; die Vorschau zeigt, welche Module ersetzt werden.
* `source` des Ergebnisses ist die des ersten Eingangs; Module anderer Quellen erhalten ihre
  eigene `source` (3.4). Inventare werden vereinigt.
* Das Ziel muss leer sein oder wird nur mit `--force` (GUI: Rückfrage) ersetzt. Ausgabe wie beim
  Erfassen als Ordner, Ordner + `.pkprofile` oder nur `.pkprofile`, wahlweise mit 7-Zip (`--7z`, 3.4).

### 4.11 Regel-Editor
* GUI-Seite *Tools → Regel-Editor*: Liste aller geladenen Regeln (Katalog und eigene, mit winget-ID,
  Herkunft und Datei), filterbar. Nichts ist vorausgewählt (opt-in).
* *Bearbeiten* öffnet die angekreuzten Regeldateien (oder eine über den Stift der Zeile) im externen
  Editor. Editor in den Einstellungen (`ui.json`, `editor`); leer = Notepad++, falls installiert, sonst
  der Windows-Editor. Fehlerhafte Regeldateien nach dem Bearbeiten zeigt die Seite beim Aktualisieren an.
* *Löschen* verschiebt die angekreuzten Regeldateien nach Rückfrage in den Papierkorb
  (`profilekit catalog delete <id>[,<id>…]`). Gelöscht wird die Datei der geltenden Regel; verdeckte
  eine eigene Regel eine Katalogregel gleicher ID, gilt danach wieder diese (wird gemeldet).
* Darunter die dauerhaft ignorierten Programme (4.8) mit „Nicht mehr ignorieren“.

### 4.12 Backup-Jobs
* Ein Backup-Job sichert die gewählten Module des **angemeldeten Benutzers dieses PCs** regelmäßig als
  neue Version `<Job>_JJJJ-MM-TT_HHMMSS` (Ordner, `.pkprofile` als ZIP oder mit 7-Zip) in einen Zielordner, lokal oder
  `\\Server\Freigabe`. VHDX- und Netzwerkquellen werden nicht gesichert.
* Ablage in der **Windows-Aufgabenplanung**, Ordner `\Win-ProfileKit\Backup`, eine Aufgabe je Job
  (Name = Jobname). Die Aufgabe läuft als der anlegende Benutzer, nur solange er angemeldet ist
  (`InteractiveToken`, kein Kennwort nötig), wahlweise mit höchsten Rechten (nur Administratoren).
  Aufruf `conhost.exe --headless profilekit.exe backup run …` – ohne Konsolenfenster.
* Zeitplan: täglich (alle *n* Tage), wöchentlich (alle *n* Wochen an gewählten Wochentagen), monatlich
  (an Tag 1–31; Monate ohne diesen Tag entfallen) jeweils ab Datum und Uhrzeit, oder bei der Anmeldung
  (2 Minuten verzögert). Verpasste Läufe werden standardmäßig nachgeholt (`StartWhenAvailable`); ein Lauf
  darf höchstens 4 Stunden dauern, parallele Läufe werden nicht gestartet.
* Der Job steht als JSON im Element `Data` der Aufgabe; Zeitplan, Rechte, „nachholen“ und „aktiviert“
  werden beim Lesen aus der Aufgabe selbst genommen, damit Änderungen in der Aufgabenplanung sichtbar sind.
  Aufgaben ohne lesbaren Job werden angezeigt und lassen sich nur löschen.
* **Versionen (FIFO)**: nach einer erfolgreichen Sicherung (Exitcode 0 oder 2) werden die ältesten Versionen
  über der gewünschten Anzahl (1–999, Standard 5) endgültig gelöscht – nur Einträge mit dem Namensmuster
  des Jobs, nie andere Dateien im Zielordner. Ein Fehlschlag löscht keine alten Versionen; eine halb
  geschriebene Version wird entfernt.
* Da `conhost --headless` den Exitcode nicht weitergibt, schreibt jeder Lauf Status und Protokoll nach
  `%LOCALAPPDATA%\Win-ProfileKit\backup-jobs\<Job>.json` bzw. `.log` (Protokoll auf ca. 1 MB begrenzt).
  Beim Umbenennen eines Jobs ziehen beide mit um; beim Löschen bleiben Sicherungen und Protokoll erhalten.
* GUI: *Erfassen → Backup-Job erstellen …* übergibt die angekreuzten Module an *Tools → Backup*.
  Dort: Liste aller Jobs (Zeitplan, nächster und letzter Lauf mit Ergebnis, Ziel, Versionen, Module)
  mit *Bearbeiten*, *Jetzt ausführen*, *Protokoll öffnen*, *Zielordner öffnen*, *Löschen* (Rückfrage)
  und das Formular für Name, Zielordner, Format, Versionen und Zeitplan. Beim Bearbeiten lässt sich die
  aktuelle Auswahl aus *Erfassen* übernehmen.
* Format „Archiv mit 7-Zip“ (`--format 7z`) packt das `.pkprofile` als 7z (3.4). Vergleich an einem
  Profil mit 95 Modulen (210 MB): ZIP-`.pkprofile` 97 MB, 7-Zip ZIP `-mx9` 94 MB, 7z LZMA2 `-mx9` 66 MB
  (etwa 6× langsamer).

### 4.13 Profil-Editor
* GUI-Seite *Tools → Profil-Editor*: listet alle gespeicherten Profile eines Profilordners (Standard: der zuletzt
  beim Erfassen verwendete, wählbar). Profil ist jeder Unterordner mit `profile.json` und jedes `.pkprofile`; ein
  Ordner und ein gleichnamiges `.pkprofile` daneben (Ausgabe „Ordner + .pkprofile“) gelten als **ein** Profil.
  Je Profil: Name, Quelle (Benutzer@Rechner), Anzahl Module, erfasst/aktualisiert am, Ablage.
* Ein Profil lässt sich aufklappen und zeigt seine Einträge (= Module) mit Häkchen; nichts ist vorausgewählt.
  „Alle selektieren“ / „Alle deselektieren“ wirken auf die Einträge dieses Profils.
* *Löschen* entfernt die angekreuzten Module aus dem Profil (`profilekit profile delete`). Modulordner gehen in den
  Papierkorb, ein umgeschriebenes `.pkprofile` ebenso in seiner alten Fassung. Alle Module eines Profils zu löschen
  ist nicht möglich (leeres Profil) – dafür das Profil selbst löschen.
* *Update* erfasst die angekreuzten Module neu (`profilekit profile update --modules …`), *Profil aktualisieren* auf
  Profilebene alle Module (ohne `--modules`). Grundlage ist die geltende Katalogregel; gibt es keine (mehr), die im
  Profil gespeicherte `module.json`. Erfasst wird in einen Zwischenordner; erst danach wird das alte Modul ersetzt.
  Die Version des Moduls bleibt, `profile.json` bekommt `updatedUtc`.
* **Quelle des Updates** ist ein Benutzer **dieses PCs**: standardmäßig die Quelle laut Profil bzw. Modul (`source`,
  3.4), sofern sie von diesem Rechner stammt und der Benutzer hier ein Profil hat; sonst (anderer Rechner, VHDX,
  Netzwerk) muss ein Benutzer ausdrücklich gewählt werden (`--user`). Weicht der gewählte Benutzer von der Quelle des
  Profils ab, bekommen die aktualisierten Module ihre eigene `source`, damit das Umschreiben beim Anwenden stimmt.
  VHDX- und Netzwerkquellen werden für Updates nicht unterstützt.
* Vor dem Ausführen zeigt die Oberfläche eine **Rückfrage** mit Profil (Name und Ablage), betroffenen Einträgen und –
  beim Update – der Quelle (Benutzer, Profilpfad, Abweichung von der Quelle im Profil). Andere Benutzer als der
  angemeldete brauchen Administratorrechte (Offline-Hive).
* `.pkprofile` werden dafür entpackt, bearbeitet und im selben Format (ZIP/7z) neu geschrieben. Gehören Ordner und
  Archiv zusammen, wird der Ordner bearbeitet und das Archiv danach aus ihm neu geschrieben. `LIESMICH.txt`/`README.txt`
  wird aktualisiert.

## 5. Architektur

```
src/ProfileKit.Core      plattformneutral: Modell, Pfad-Token, Umschreiben, Paketformat,
                         Capture/Apply-Logik, Planung, winget-Export-Parser, Katalog
src/ProfileKit.Windows   Registry, Offline-Hives (RegLoadKey), Benutzerprofile,
                         Benutzer anlegen, winget-Aufrufe, Live-Aktivierung
src/ProfileKit.Cli       profilekit.exe – für OEM-Lauf, Skripte und Tests
src/ProfileKit.Mcp       MCP-Server (Phase 3)
src/ProfileKit.App       WinUI 3 (Windows App SDK 1.8), unpackaged + self-contained; Anzeigen über
                         Core/Windows, Aktionen über profilekit.exe (gleicher Weg wie Skripte/OEM-Lauf)
rules/                   Regelkatalog (JSON)
```

* .NET 11, C#, `Nullable` an, Warnungen sind Fehler.
* Core hat keine Windows-Abhängigkeit und ist vollständig per Unit-Test abgedeckt.
  Registry-Zugriffe laufen über `IRegistryBackend` (Windows-Implementierung und
  In-Memory-Implementierung für Tests).
* Build und Tests in GitHub Actions auf `windows-latest`.

## 6. CLI (Version 1)

```
profilekit users                                   lokale Benutzerprofile anzeigen
profilekit inventory [--out datei.json]            installierte Software + passende Regeln
profilekit catalog                                 Regelkatalog anzeigen
profilekit catalog delete <id>[,<id>…]             Regeldateien in den Papierkorb
profilekit capture  --out <Ordner> --name <Name> (--modules a,b | --installed)
                    [--user <Name>] [--zip | --zip-only] [--7z]
profilekit collect  --out <Ordner|\\Server\Freigabe> [--user <Name>] [--name <Name>] [--only <Muster>] [--no-windows] [--zip | --zip-only] [--7z]
profilekit compare  --profile <Ordner>
profilekit vhdx users --vhdx <Datei>       (capture/collect zusätzlich mit --vhdx <Datei> [--user <Name>])
profilekit info     --profile <Ordner>
profilekit profile delete --profile <Ordner|.pkprofile> --modules a,b
profilekit profile update --profile <Ordner|.pkprofile> [--modules a,b] [--user <Name>]
profilekit merge    <Profil> <Profil> … --out <Ordner> [--name <Name>] [--prefer-first] [--skip <Modul>[@<Nr.>],…] [--zip | --zip-only] [--7z] [--force]
profilekit backup create --name <Job> --modules a,b --out <Ordner> [--keep <n>] [--format zip|7z|folder]
                    [--schedule daily|weekly|monthly|logon] [--start JJJJ-MM-TT] [--at HH:mm] [--every <n>]
                    [--days mon,fri] [--day <1-31>] [--highest] [--no-catch-up] [--force | --replace <alter Job>]
profilekit backup list | delete --name <Job>
profilekit backup run --name <Job> --modules a,b --out <Ordner> [--keep <n>] [--zip-only [--7z]]
profilekit apply    --profile <Ordner>
                    (--current-user | --user <Name> | --default-user | --create-user <Name>)
                    [--install | --installed-only] [--only <muster>] [--dry-run] [--no-backup]
profilekit user create <Name> [--admin] [--password-stdin]
profilekit learn start [--machine] [--exclude <Muster;Muster>]
profilekit learn diff
profilekit learn stop --id <modul-id> [--name <Programm>] [--winget <id>] [--out <Datei>] [--force]
profilekit ai status | models | config | key set|remove
profilekit ai discover --app <Programm> [--winget <id>] [--id <modul-id>] [--provider …] [--model …]
profilekit ai discover (--from-oemproj <Datei> | --from-winget <Datei> | --installed) [--limit n] [--retry] [--dry-run]
profilekit ai proposals [--show <id>] | accept <id>|all [--force] | reject <id>|all
profilekit ai ignore [<winget-ID|Programm> [--name <Name>] [--reason <Text>]] | unignore <Eintrag>
profilekit mcp | mcp install [--uninstall] | mcp config
Global: --lang de|en, --rules <Ordner>, --verbose
```

## 7. Umsetzungsphasen

| Phase | Inhalt |
|---|---|
| **1** | Core, Windows-Schicht, CLI: Katalog, Inventar, Capture, Apply (alle Zielarten), Benutzer anlegen, Windows-Module, CI |
| **2** | Lernmodus ✅, Sammler über Freigabe ✅, Abgleich Quelle/Ziel ✅, Offline-VHDX ✅, Netzwerkquelle ✅ |
| **3** | MCP-Server ✅, KI-Stufen 1a (Claude Desktop) ✅ / 1b (Claude Code, Codex CLI, Copilot CLI) ✅ / 2 ✅ / 3 ✅, Regelvorschläge mit Validierung ✅ |
| **4** | WinUI-3-Oberfläche (DE/EN) ✅ – Übersicht, Erfassen, Anwenden, Lernmodus, KI-Suche mit Vorschlägen, Tools (Zusammenführen, Regel-Editor, Profil-Editor, Backup-Jobs), Einstellungen |
| **5** | Integration in den OEM-Skriptgenerator (eigener PR dort) |

## 8. Bewusst ausgeschlossen (Version 1)

Passwörter und DPAPI-geschützte Daten, Lizenzaktivierungen (außer Keyfiles),
Startmenü-Layout und Taskleisten-Pins, Ordnerumleitung, portable Programme,
Domäne/Entra ID, direkte Übertragung von Rechner zu Rechner, Verschlüsselung.
