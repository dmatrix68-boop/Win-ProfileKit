using ProfileKit.Core.Text;

namespace ProfileKit.Cli;

internal static class HelpText
{
    public static string Get() => Localizer.Language == "de" ? German : English;

    private const string German = """
        Win-ProfileKit – App- und Windows-Einstellungen als Profil erfassen und anwenden

        Befehle:
          users                           lokale Benutzerprofile anzeigen
          catalog                         Regelkatalog anzeigen
          catalog delete <id>[,<id>…]     Regeldatei(en) in den Papierkorb
          inventory [--out datei.json]    installierte Software (winget) und passende Regeln
          capture --out <Ordner> --name <Name> (--modules a,b | --installed) [--user <Name>] [--zip | --zip-only] [--7z]
                                          Profil erfassen; Module als Liste oder Muster (windows.*),
                                          --installed = alle installierten Programme mit Regel;
                                          --zip zusätzlich als .pkprofile, --zip-only nur .pkprofile (kein Ordner),
                                          --7z .pkprofile mit 7-Zip (7z/LZMA2, max. Kompression; meist deutlich kleiner)
          collect --out <Ordner|\\Server\Freigabe> [--user <Name>] [--vhdx <Datei> | --remote <\\PC>] [--name <Name>] [--only <Muster>] [--no-windows] [--zip | --zip-only] [--7z]
                                          Sammler für den Quellrechner (auch direkt von einer Freigabe):
                                          alle installierten Programme mit Regel + Windows + Inventar
          compare --profile <Ordner|.pkprofile>
                                          Abgleich mit diesem Rechner: installiert / installierbar / fehlt
          vhdx users --vhdx <Datei>       Benutzer in der VHDX einer heruntergefahrenen VM anzeigen;
                                          capture/collect lesen mit --vhdx <Datei> [--user <Name>] aus dem Image
          remote users --remote <\\PC>    Benutzer eines anderen Rechners über die Freigabe C$ anzeigen;
                                          capture/collect lesen mit --remote <\\PC> [--user <Name>] von dort
                                          (Benutzer dort abgemeldet, Adminrechte auf beiden Rechnern)
          info --profile <Ordner|.pkprofile>
                                          Inhalt eines Profils anzeigen
          merge <Profil> <Profil> … --out <Ordner> [--name <Name>] [--prefer-first] [--skip <Modul>[@<Nr.>],…]
                [--zip | --zip-only] [--7z] [--force]
                                          Profile (Ordner oder .pkprofile) zusammenführen; bei gleichen Modulen
                                          gewinnt das spätere Profil (--prefer-first: das frühere); --skip wählt
                                          Module ab, mit @<Nr.> nur im Eingang Nr. (ab 1), z. B. winrar@1,7zip
          profile delete --profile <Ordner|.pkprofile> --modules a,b
                                          Module aus einem Profil entfernen (Modulordner bzw. altes Archiv in den
                                          Papierkorb; ein gleichnamiges .pkprofile neben dem Ordner wird neu geschrieben)
          profile update --profile <Ordner|.pkprofile> [--modules a,b] [--user <Name>]
                                          Module neu erfassen (ohne --modules alle) – vom Benutzer laut Profil, wenn
                                          er von diesem PC stammt, sonst mit --user von einem Benutzer dieses PCs
          backup create --name <Job> --modules a,b --out <Ordner> [--keep <n>] [--format zip|7z|folder]
                [--schedule daily|weekly|monthly|logon] [--start JJJJ-MM-TT] [--at HH:mm] [--every <n>]
                [--days mon,fri] [--day <1-31>] [--highest] [--no-catch-up] [--force | --replace <alter Job>]
                                          Backup-Job in der Aufgabenplanung (\Win-ProfileKit\Backup) anlegen: erfasst
                                          die Module des angemeldeten Benutzers als <Job>_JJJJ-MM-TT_HHMMSS und behält
                                          die neuesten <n> Versionen (Standard 5)
          backup list                     Backup-Jobs anzeigen (Zeitplan, Ziel, nächster/letzter Lauf)
          backup delete --name <Job>      Backup-Job entfernen (Sicherungen bleiben)
          backup run --name <Job> --modules a,b --out <Ordner> [--keep <n>] [--zip-only [--7z]]
                                          eine Sicherung jetzt erstellen und alte Versionen löschen (so ruft die
                                          Aufgabe auf; Protokoll in %LOCALAPPDATA%\Win-ProfileKit\backup-jobs)
          apply --profile <Ordner|.pkprofile>
                (--current-user | --user <Name> | --default-user | --create-user <Name>)
                [--install | --installed-only] [--only <Muster>] [--dry-run] [--no-backup] [--no-machine]
                                          Profil anwenden; --install installiert fehlende Programme,
                                          --installed-only nur Programme, die hier installiert sind
          user create <Name> [--admin] [--password-stdin]
                                          lokalen Benutzer anlegen und Profil sofort erzeugen
          learn start [--machine] [--exclude <Muster;Muster>]
                                          Lernmodus: Momentaufnahme vor dem Ändern der Einstellungen
          learn diff                      bisherige Änderungen anzeigen (Sitzung läuft weiter)
          learn stop --id <modul-id> [--name <Programm>] [--winget <winget-id>] [--out <datei>] [--force]
                                          Änderungen auswerten und als Regel speichern
                                          (Standard: %LOCALAPPDATA%\Win-ProfileKit\rules)

        KI:
          ai status                       gefundene KI-Anwendungen, Ollama (samt geladener Modelle), Grafikspeicher,
                                          OpenRouter, gewählte Stufe
          ai discover --app <Programm> [--winget <id>] [--id <modul-id>]
                [--provider auto|claude-code|codex|copilot|ollama|openrouter] [--model <m>] [--accept-cloud]
                [--keep-loaded]
                                          KI sucht die Einstellungen und legt einen Regelvorschlag ab;
                                          Ollama-Modell danach entladen (außer --keep-loaded)
          ai discover (--from-oemproj <Datei> | --from-winget <Datei> | --installed)
                [--limit n] [--retry] [--dry-run] [--only <id,id,…>]
                                          Stapelmodus: alle Programme ohne Regel nacheinander untersuchen
                                          (--only: nur diese Module aus dem Trockenlauf)
          ai proposals [--show <id>]      offene Vorschläge anzeigen
          ai accept <id>|all [--force]    Vorschlag(e) als Regel übernehmen
          ai reject <id>|all              Vorschlag(e) verwerfen
          ai ignore <winget-ID|Programm> [--name <Name>] [--reason <Text>]
                                          dauerhaft ignorieren (eigene Entscheidung, keine Einstellungen);
                                          ohne Argument: Liste anzeigen
          ai unignore <Eintrag>           nicht mehr ignorieren
          ai models --provider ollama|openrouter [--filter <text>] [--all]
                                          verfügbare Modelle (live)
          ai config [--provider …] [--ollama-url …] [--ollama-model …] [--ollama-timeout <s>] [--ollama-unload on|off]
                [--ollama-autostart on|off] [--openrouter-model …] [--max-steps n] [--accept-cloud | --revoke-cloud]
          ai unload                       alle Modelle aus Ollama entladen, Grafikspeicher freigeben
          ai start [--wait <s>]           lokalen Ollama-Server im Hintergrund starten, falls er nicht läuft
          ai key set [--stdin] | ai key remove
                                          OpenRouter-Key in der Anmeldeinformationsverwaltung
          mcp                             MCP-Server (stdio) für Claude Desktop, Claude Code u. a.
          mcp install [--uninstall]       in Claude Desktop eintragen bzw. austragen
          mcp config                      Konfiguration für andere MCP-Clients ausgeben

        Global:
          --lang de|en       Sprache (Standard: Systemsprache, auch PROFILEKIT_LANG)
          --rules <Ordner>   zusätzlicher Regelordner
          --verbose          Details bei Fehlern

        Exitcodes: 0 OK · 1 Fehler · 2 Teilerfolg (Warnungen) · 3 ungültige Argumente
        """;

    private const string English = """
        Win-ProfileKit – capture app and Windows settings as a profile and apply them

        Commands:
          users                           list local user profiles
          catalog                         list the rule catalog
          catalog delete <id>[,<id>…]     move rule file(s) to the Recycle Bin
          inventory [--out file.json]     installed software (winget) and matching rules
          capture --out <folder> --name <name> (--modules a,b | --installed) [--user <name>] [--zip | --zip-only] [--7z]
                                          capture a profile; modules as list or pattern (windows.*),
                                          --installed = every installed program that has a rule;
                                          --zip also as .pkprofile, --zip-only just the .pkprofile (no folder),
                                          --7z .pkprofile packed with 7-Zip (7z/LZMA2, max. compression; usually much smaller)
          collect --out <folder|\\server\share> [--user <name>] [--vhdx <file> | --remote <\\PC>] [--name <name>] [--only <pattern>] [--no-windows] [--zip | --zip-only] [--7z]
                                          collector for the source computer (also straight from a share):
                                          every installed program with a rule + Windows + inventory
          compare --profile <folder|.pkprofile>
                                          compare with this computer: installed / installable / missing
          vhdx users --vhdx <file>        list users in the VHDX of a shut-down VM;
                                          capture/collect read from the image with --vhdx <file> [--user <name>]
          remote users --remote <\\PC>    list users of another computer via its C$ share;
                                          capture/collect read from there with --remote <\\PC> [--user <name>]
                                          (user signed out there, admin rights on both computers)
          info --profile <folder|.pkprofile>
                                          show the contents of a profile
          merge <profile> <profile> … --out <folder> [--name <name>] [--prefer-first] [--skip <module>[@<no.>],…]
                [--zip | --zip-only] [--7z] [--force]
                                          merge profiles (folders or .pkprofile); for a module present in several,
                                          the later profile wins (--prefer-first: the earlier one); --skip leaves
                                          modules out, with @<no.> only in input no. (from 1), e.g. winrar@1,7zip
          profile delete --profile <folder|.pkprofile> --modules a,b
                                          remove modules from a profile (module folders or the old archive go to the
                                          Recycle Bin; a .pkprofile of the same name next to the folder is rewritten)
          profile update --profile <folder|.pkprofile> [--modules a,b] [--user <name>]
                                          capture modules again (all without --modules) – from the user recorded in
                                          the profile if it comes from this PC, otherwise --user names a user of this PC
          backup create --name <job> --modules a,b --out <folder> [--keep <n>] [--format zip|7z|folder]
                [--schedule daily|weekly|monthly|logon] [--start YYYY-MM-DD] [--at HH:mm] [--every <n>]
                [--days mon,fri] [--day <1-31>] [--highest] [--no-catch-up] [--force | --replace <old job>]
                                          create a backup job in Task Scheduler (\Win-ProfileKit\Backup): captures the
                                          signed-in user's modules as <job>_YYYY-MM-DD_HHMMSS and keeps the newest
                                          <n> versions (default 5)
          backup list                     list backup jobs (schedule, target, next/last run)
          backup delete --name <job>      remove a backup job (backups stay)
          backup run --name <job> --modules a,b --out <folder> [--keep <n>] [--zip-only [--7z]]
                                          create a backup now and delete old versions (this is what the task
                                          runs; log in %LOCALAPPDATA%\Win-ProfileKit\backup-jobs)
          apply --profile <folder|.pkprofile>
                (--current-user | --user <name> | --default-user | --create-user <name>)
                [--install | --installed-only] [--only <pattern>] [--dry-run] [--no-backup] [--no-machine]
                                          apply a profile; --install installs missing programs,
                                          --installed-only only programs installed here
          user create <name> [--admin] [--password-stdin]
                                          create a local user and its profile right away
          learn start [--machine] [--exclude <pattern;pattern>]
                                          learning mode: snapshot before changing the settings
          learn diff                      show changes so far (session keeps running)
          learn stop --id <module-id> [--name <program>] [--winget <winget-id>] [--out <file>] [--force]
                                          evaluate the changes and save them as a rule
                                          (default: %LOCALAPPDATA%\Win-ProfileKit\rules)

        AI:
          ai status                       AI applications found, Ollama (with loaded models), video memory,
                                          OpenRouter, chosen tier
          ai discover --app <program> [--winget <id>] [--id <module-id>]
                [--provider auto|claude-code|codex|copilot|ollama|openrouter] [--model <m>] [--accept-cloud]
                [--keep-loaded]
                                          the AI looks for the settings and stores a rule proposal;
                                          unloads the Ollama model afterwards (unless --keep-loaded)
          ai discover (--from-oemproj <file> | --from-winget <file> | --installed)
                [--limit n] [--retry] [--dry-run] [--only <id,id,…>]
                                          batch mode: examine every program without a rule in turn
                                          (--only: just these modules from the dry run)
          ai proposals [--show <id>]      list open proposals
          ai accept <id>|all [--force]    accept proposal(s) as rules
          ai reject <id>|all              discard proposal(s)
          ai ignore <winget-id|program> [--name <name>] [--reason <text>]
                                          ignore permanently (your decision, no settings);
                                          without argument: show the list
          ai unignore <entry>             stop ignoring
          ai models --provider ollama|openrouter [--filter <text>] [--all]
                                          available models (live)
          ai config [--provider …] [--ollama-url …] [--ollama-model …] [--ollama-timeout <s>] [--ollama-unload on|off]
                [--ollama-autostart on|off] [--openrouter-model …] [--max-steps n] [--accept-cloud | --revoke-cloud]
          ai unload                       unload all models from Ollama, release video memory
          ai start [--wait <s>]           start the local Ollama server in the background if it is not running
          ai key set [--stdin] | ai key remove
                                          OpenRouter key in Windows Credential Manager
          mcp                             MCP server (stdio) for Claude Desktop, Claude Code and others
          mcp install [--uninstall]       register in / remove from Claude Desktop
          mcp config                      print configuration for other MCP clients

        Global:
          --lang de|en       language (default: system language, also PROFILEKIT_LANG)
          --rules <folder>   additional rules folder
          --verbose          details on errors

        Exit codes: 0 OK · 1 error · 2 partial success (warnings) · 3 invalid arguments
        """;
}
