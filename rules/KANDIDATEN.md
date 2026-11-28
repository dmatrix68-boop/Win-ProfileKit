# Regel-Kandidaten

Programme aus dem Standard-Set (`MusterPC2.oemproj.json`), für die es **noch keine**
Katalogregel gibt. Die Regeln im Katalog enthalten nur Speicherorte, die gesichert bekannt
sind. Alles hier wird mit Lernmodus bzw. KI-Agent (Phase 2/3) ermittelt und dann als Regel
übernommen.

## Zu ermitteln (Lernmodus / KI)

| Programm | winget-ID | Vermutung / offene Frage |
|---|---|---|
| – | | Alle Programme aus dem Standard-Set haben eine Regel. |

## Bewusst ohne Regel

| Programm | Grund |
|---|---|
| App Installer, .NET Desktop/Native Runtime, Microsoft.UI.Xaml, Windows App SDK | Laufzeitumgebungen ohne Einstellungen |
| Outlook für Windows, Teams | Einstellungen liegen im Microsoft-Konto |
| Quick Share, Bing Wallpaper, Modern Winver, LockHunter, ForensiT Transwiz | keine nennenswerten Einstellungen |

## KI-Vorschläge, die nicht in den Katalog kamen

Aus dem Stapellauf auf dem Rechner des Nutzers (115 Vorschläge, 71 übernommen und überarbeitet). Diese
Vorschläge wurden geprüft und abgelehnt – meist Laufzeitbibliotheken/Treiber ohne Einstellungen, Konto- oder
Sync-Zustand, rechnergebundene Daten oder Zugangsdaten, die sich nicht sicher entfernen lassen.

| Programm | winget-ID | Grund |
|---|---|---|
| Amazon Send to Kindle | `Amazon.SendToKindle` | nur die Geräteliste des Kontos (wird nach Anmeldung neu geladen) |
| Futuremark SystemInfo | `Futuremark.FuturemarkSystemInfo` | keine Einstellungen; Herstellerschlüssel enthält nur einen 3DMark-Lizenzwert |
| Google Drive (Drive for Desktop) | `Google.GoogleDrive` | Sync-Zustand des Kontos (>250 MB) – nach Anmeldung neu einrichten |
| FFmpeg (Gyan) | `Gyan.FFmpeg` | Kommandozeile ohne Einstellungen; Pfad enthält die Paketversion |
| Intel® Driver & Support Assistant | `Intel.IntelDriverAndSupportAssistant` | nur Zustandswerte (installiert, letzte Benachrichtigung) |
| Intel(R) Extreme Tuning Utility | `Intel.IntelExtremeTuningUtility` | Tuning-Profile (Spannung/Takt) sind hardwarespezifisch – Übertragung riskant |
| Bluetooth Tweaker | `LuculentSystems.BluetoothTweaker` | Einstellungen je Bluetooth-Gerät in HKLM plus rechnergebundene Lizenzdaten |
| Microsoft 365 Copilot | `Microsoft.365Copilot` | Browserprofil (>1 GB) mit Konto- und Sitzungsdaten |
| Microsoft-System-CLR-Typen für SQL Server 2019 | `Microsoft.CLRTypesSQLServer.2019` | Laufzeitbibliothek, nur Deinstallationsdaten |
| Microsoft DirectX | `Microsoft.DirectX` | Laufzeit; UserGpuPreferences sind Windows-Grafikeinstellungen je EXE-Pfad |
| Microsoft Edge Beta | `Microsoft.Edge.Beta` | Browserprofil; Secure Preferences sind an den Rechner gebunden – Edge-Synchronisierung nutzen |
| Microsoft GameInput | `Microsoft.GameInput` | Laufzeit/Redist |
| Microsoft OneDrive | `Microsoft.OneDrive` | Sync-Zustand des Kontos – nach Anmeldung neu einrichten |
| Microsoft Server Speech Platform Runtime | `Microsoft.ServerSpeechPlatformRuntime` | Laufzeit, Vorschlag enthielt nur Sprachprofil-Zuordnungen |
| Microsoft Visual C++ Runtime (VCLibs 12.0) | `Microsoft.VCLibs.12` | Laufzeitbibliothek ohne Einstellungen |
| Microsoft Visual C++ Runtime (VCLibs 14.0) | `Microsoft.VCLibs.14` | Laufzeitbibliothek ohne Einstellungen |
| Microsoft Visual C++ 2015-2022 Runtime (Desktop, x64/x86) | `Microsoft.VCLibs.Desktop.14` | Laufzeitbibliothek ohne Einstellungen |
| Visual Studio Build Tools 2022 | `Microsoft.VisualStudio.2022.BuildTools` | keiner der Orte existiert; Instanz-ID ist rechnerspezifisch |
| Visual Studio Community 2026 Insiders | `Microsoft.VisualStudio.Community.Insiders` | Ordner/Schlüssel enthalten die rechnerspezifische Instanz-ID (18.0_xxxxxxxx) |
| Microsoft Visual Studio Tools for Office Runtime (VSTOR) | `Microsoft.VSTOR` | Laufzeit; nur Add-in-Metadaten anderer Programme |
| Microsoft Web Deploy | `Microsoft.WebDeploy` | nur Installationswerte in HKLM |
| Microsoft WinApp Runtime (Windows App Runtime) | `Microsoft.WinAppCli` | Laufzeit, keine Einstellungen |
| Windows ADK | `Microsoft.WindowsADK` | nur Telemetrie-OptIn |
| Windows ADK WinPE Addon | `Microsoft.WindowsADK.WinPEAddon` | nur Telemetrie-OptIn |
| Windows Admin Center | `Microsoft.WindowsAdminCenter` | Server-Konfiguration mit Rechnername/Zertifikat, maschinenspezifisch |
| Microsoft.WindowsApp | `Microsoft.WindowsApp` | Vorschlag beschreibt eine andere App (winapp-CLI), nur Erststart-Marker |
| Windows SDK 10.0.28000 | `Microsoft.WindowsSDK.10.0.28000` | nur Telemetrie-OptIn |
| WSL (Windows Subsystem for Linux) | `Microsoft.WSL` | Lxss enthält die Registrierung der Distributionen (Pfad zur VHDX) – Kopieren würde WSL beschädigen |
| Vortex (Nexus Mods) | `NexusMods.Vortex` | state.v2 (LevelDB) enthält den Nexus-API-Schlüssel und lässt sich nicht bereinigen |
| NVIDIA PhysX-Systemsoftware | `Nvidia.PhysX` | Laufzeitbibliothek, nur HKLM-Installationswerte |
| NVIDIA Video Effects SDK (Maxine SDK) | `Nvidia.VideoEffectsSDK.20xx-Turing` | SDK, nur Installationspfad |
| Node.js | `OpenJS.NodeJS` | .npmrc-Tokens (//host/:_authToken) lassen sich per INI-Redact nicht sicher entfernen; %APPDATA%\npm sind installierte Pakete |
| Python Launcher | `Python.Launcher` | nur Installationsregistrierung |
| Python 3.11 | `Python.Python.3.11` | PythonCore-Registrierung (Installationspfad) – Kopieren würde falsche Pfade eintragen |
| SSHFS-Win | `SSHFS-Win.SSHFS-Win` | nur Cygwin-Standarddateien und Installationspfad |
| Snagit 2027 | `TechSmith.Snagit.2027` | 311 MB inkl. Bibliothek; Registry enthält Upload-Kennwort und Produktschlüssel und lässt sich nicht wertweise bereinigen |
| Ubisoft Connect | `Ubisoft.Connect` | settings.yaml enthält Anmeldefelder, YAML lässt sich nicht bereinigen |
| Unigine Superposition Benchmark 1.1 | `Unigine.SuperpositionBenchmark` | nur Zustand des Dateidialogs |
| Unigine Valley Benchmark 1.0 | `Unigine.ValleyBenchmark` | nur Zustand des Dateidialogs (geraten, nicht geprüft) |
| Steam | `Valve.Steam` | loginusers.vdf/config.vdf enthalten Anmeldedaten; Einstellungen kommen über Steam Cloud |
| Ventoy | `Ventoy.Ventoy` | Plugin-Konfiguration gehört auf den USB-Stick; Pfad enthält die Paketversion |
| ViGEm Bus Driver | `ViGEm.ViGEmBus` | Treiber, nur Installationswerte |
| WinFsp | `WinFsp.WinFsp` | Treiber; HKLM-Dienstdefinitionen |
| WireGuard | `WireGuard.WireGuard` | Tunnelkonfiguration mit privatem Schlüssel (DPAPI, LocalSystem) – nicht übertragbar, darf nicht ins Profil |
