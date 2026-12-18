<p align="center"><img src="assets/icon/profilekit-256.png" width="128" alt="Win-ProfileKit logo"></p>

# Win-ProfileKit

*English · [Deutsch](README.de.md)*

Captures the settings of installed programs and the Windows settings of a reference user as
reusable **profiles** and applies them to **any user** – including winget installation of
missing programs. Built for test users on installation VMs, for moving to a new computer and
for the OEM script run ([OEM-script-gen](https://github.com/dmatrix68-boop/OEM-script-gen)).

Windows 11 x64 · GUI (WinUI 3) and command line · English/German ·
Requirements and roadmap: [SPEC.md](SPEC.md) (German)

<p align="center"><img src="docs/screenshots/en/capture.png" width="800" alt="Win-ProfileKit: capture a profile"></p>

## Features

* **Rule catalog** (`rules/`): which files and registry keys belong to each program – currently
  106 programs (including PowerToys, Windows Terminal, Total Commander, WinRAR with keyfile,
  Everything, XnView MP, VLC, HandBrake, Ditto, RustDesk, UniGetUI, Windhawk, Adobe Acrobat,
  calibre, Git, VS Code, foobar2000, Plex, Discord …) and Windows modules for mouse, mouse
  pointer and touch, colors, background, themes, lock screen, Start, taskbar, fonts, text input,
  Dynamic Lighting, device usage, context menu, privacy, keyboard, gaming, clipboard history and Explorer. Open and deliberately rejected programs:
  [rules/KANDIDATEN.md](rules/KANDIDATEN.md).
* **Sources**: this PC (current or another user), the **VHDX** of a shut-down Hyper-V VM or
  **another computer on the network** (`\\PC\C$`, user signed out there).
* **Capture**: paths are stored neutrally (`%APPDATA%\…`), caches and logs are excluded,
  credentials are removed via `redact`, license keyfiles (e.g. `rarreg.key`) are included. Output
  as a folder, as a `.pkprofile` archive or both; the archive optionally packed with **7-Zip at
  maximum compression** (`--7z`, usually much smaller). Apply reads both archive formats.
* **Collector** (`collect`): every installed program with a rule plus Windows settings and an
  inventory in one step – also straight to a network share.
* **Apply** to the current user, another user (also signed out – the hive is loaded offline), the
  Default profile or a **newly created** user. Profile paths inside files and registry values are
  rewritten for the target user. **Compare** with the target computer (installed / installable via
  winget / missing) and optionally apply only programs already installed there.
* **winget**: install missing programs before configuring them (`--install`).
* **Backup** of existing files and values before overwriting, **dry run** with `--dry-run`.
* **Merge profiles** (`merge`): combine several profiles into one, e.g. the programs of one user
  with the Windows settings of another. Duplicate modules are taken from the later profile (or the
  earlier one with `--prefer-first`); `--skip` leaves out individual modules, per profile if needed
  (`winrar@1`); each module keeps its source user for path rewriting.
* **Edit profiles** (`profile delete | update`): remove individual modules from a saved profile or
  capture them again – one, several or the whole profile. An update reads from the user recorded in
  the profile (if it comes from this PC) or from a user of this PC you choose; `.pkprofile` archives
  are rewritten in their format (ZIP/7z).
* **Backup jobs** (`backup`): back up the selected modules regularly (daily, weekly, monthly or at
  sign-in) as a new version to a folder – a network drive works too. The jobs live in Windows Task
  Scheduler (`\Win-ProfileKit\Backup`), run without a window under your own account and keep the
  newest *n* versions (the oldest one is deleted).
* **Learning mode**: `learn start` → change the program's settings → `learn stop --id <module>`
  turns the before/after difference into a rule (noise such as caches, logs and MRU lists is
  filtered out).
* **AI discovery**: an AI finds where a program stores its settings – via Claude Code, Codex CLI
  (ChatGPT account), GitHub Copilot CLI, a local Ollama installation or OpenRouter. With
  `mcp install` the same tools are available in Claude Desktop. The AI can only read and never
  sees credentials or license files; its results are proposals you accept or discard. **Batch
  mode** for every program without a rule (from an OEM project, a winget export or the installed
  programs) with selection from the dry run; programs already reviewed and rejected
  ([rules/rejected.list](rules/rejected.list)) are not proposed again, and neither are programs you chose to
  **ignore permanently** ("no settings", your own list in `%LOCALAPPDATA%\Win-ProfileKit\ignored.list`). **Metrics**: tokens/s per step and statistics at the
  end (tokens, speed, duration, cost).

## GUI

`profilekit-gui.exe` (WinUI 3) offers the same functions in windows:

* **Capture** – choose the source (*This PC*, *VHDX image*, *Network*), pick a user of that source
  and tick the programs. The list shows which programs have settings for that user. "Collect
  everything installed" runs the collector; the target folder can be a share (`\\NAS\Profiles\…`).
* **Apply** – current, other or new user or the Default profile, compare with this computer, dry
  run.
* **Learning mode**, **AI discovery** (switchable AI tier, batch mode, proposal list),
  **Tools** (merge profiles: pick `.pkprofile` files or folders, set the order, expand a profile to
  deselect modules (All/None), preview of duplicate and replaced modules; **profile editor**: all profiles in
  a folder, expand one to see its entries, "Select all"/"Deselect all", delete or update the ticked entries or
  update the whole profile – after a confirmation that names the profile and the source user of the update;
  **rule editor**: list of all rules,
  open ticked ones in your editor or move them to the Recycle Bin, undo "ignore permanently"; **backup**: show,
  change, run right away and delete the backup jobs in Task Scheduler – new jobs come from "Create backup job …"
  on the *Capture* page with the modules ticked there; schedule, target folder, format and number of versions),
  **Settings**
  (language, color theme – system default, light or dark, editor for rules – default Notepad++, AI tiers, Ollama timeout, unloading and autostart, OpenRouter key, Claude Desktop) and **About**.

All actions run through `profilekit.exe`; its output appears in the log at the bottom (with
"Copy"; drag the grip at its top edge to change its height, or use the full-view toggle to fill
the window), running metrics in the status line. Without administrator rights the GUI offers to
restart as administrator. Window position and size are remembered.

<table>
  <tr>
    <td width="50%"><a href="docs/screenshots/en/overview.png"><img src="docs/screenshots/en/overview.png" alt="Overview"></a><br><sub>Overview</sub></td>
    <td width="50%"><a href="docs/screenshots/en/apply.png"><img src="docs/screenshots/en/apply.png" alt="Apply a profile"></a><br><sub>Apply a profile</sub></td>
  </tr>
  <tr>
    <td width="50%"><a href="docs/screenshots/en/learn.png"><img src="docs/screenshots/en/learn.png" alt="Learning mode"></a><br><sub>Learning mode</sub></td>
    <td width="50%"><a href="docs/screenshots/en/ai.png"><img src="docs/screenshots/en/ai.png" alt="AI discovery"></a><br><sub>AI discovery</sub></td>
  </tr>
</table>

## Download

From [Releases](https://github.com/dmatrix68-boop/Win-ProfileKit/releases/latest):

| File | Contents |
|---|---|
| `Win-ProfileKit-<version>-win-x64.zip` | **Recommended.** GUI + CLI, self-contained – unzip, run `profilekit-gui.exe`, no installation needed. |
| `Win-ProfileKit-<version>-win-x64-light.zip` | **Light**: much smaller, without runtimes. Uses the installed .NET 11 runtime and Windows App Runtime (WinUI 3). `profilekit-gui.exe` checks both, installs what is missing (official Microsoft installers, signature verified; .NET needs administrator rights) and starts the GUI. |
| `profilekit-cli-<version>-win-x64.zip` | Only `profilekit.exe` + rule catalog, self-contained – for the OEM run. |
| `SHA256SUMS.txt` | Checksums. |

The unpacked folder contains only `profilekit-gui.exe` (small launcher), `profilekit.exe` (CLI),
`rules\` (rule catalog), `app\` (the actual GUI with all dependencies) and `7-Zip\`
(7-Zip to read and write `.pkprofile` in 7z format, also in the CLI package).

For scripts (Light package): `powershell -ExecutionPolicy Bypass -File app\Install-DotNetRuntime.ps1 [-CheckOnly]`
and `… app\Install-WindowsAppRuntime.ps1 [-CheckOnly]` (exit code 0 = runtime present/installed,
2 = missing with `-CheckOnly`, 1 = error).

## Examples

```bat
:: capture a profile from the current user
profilekit capture --out \\nas\profiles\Dev --name Dev --modules notepadplusplus,7zip,windows.*

:: capture every installed program with a rule, archive only (Dev.pkprofile)
profilekit capture --out D:\Profiles\Dev --name Dev --installed --modules windows.* --zip-only

:: the same with 7-Zip at maximum compression (7z/LZMA2) – apply reads it just the same
profilekit capture --out D:\Profiles\Dev --name Dev --installed --modules windows.* --zip-only --7z

:: apply to a new test user and install missing programs (as administrator)
profilekit apply --profile \\nas\profiles\Dev --create-user test1 --admin --install

:: move via a network share – on the old computer (started straight from the share):
\\nas\tools\profilekit.exe collect --out \\nas\profiles
:: … on the new computer: compare, then install what is missing or configure only what is there
profilekit compare --profile \\nas\profiles\OLD-PC_max
profilekit apply --profile \\nas\profiles\OLD-PC_max --current-user --install
profilekit apply --profile \\nas\profiles\OLD-PC_max --current-user --installed-only

:: read the old computer over the network from the new one (max signed out there, as administrator)
profilekit remote users --remote \\OLD-PC
profilekit collect --remote \\OLD-PC --user max --out D:\Profiles

:: from the VHDX of a shut-down Hyper-V VM (as administrator)
profilekit vhdx users --vhdx "D:\Hyper-V\Test-VM\Virtual Hard Disks\Test-VM.vhdx"
profilekit collect --vhdx "D:\Hyper-V\Test-VM\Virtual Hard Disks\Test-VM.vhdx" --user test1 --out \\nas\profiles

:: merge two profiles into one archive (for duplicate modules the later profile wins)
profilekit merge D:\Profiles\Anna.pkprofile D:\Profiles\Windows-Base.pkprofile --out D:\Profiles\Team --zip-only

:: edit a profile: remove a module, capture two modules again from the user recorded in the profile
profilekit profile delete --profile D:\Profiles\Anna --modules winrar
profilekit profile update --profile D:\Profiles\Anna --modules notepadplusplus,windows.mouse

:: backup job: back up on Mondays and Fridays at 8 pm, keep the newest 10 versions
profilekit backup create --name Anna --modules "windows.*,notepadplusplus" --out \\nas\backup\Anna --keep 10 --schedule weekly --days mon,fri --at 20:00
profilekit backup list

:: in the OEM run (phase 2, user context)
profilekit apply --profile C:\Install\ProfileKit\Profiles\Dev.pkprofile --current-user --install
```

Learn a rule for a new program:

```bat
profilekit learn start
:: … open the program, change settings, close the program …
profilekit learn stop --id wiztree --name WizTree --winget AntibodySoftware.WizTree
```

Find a rule with AI:

```bat
profilekit ai status                              :: what is installed, which tier is used?
profilekit ai discover --app WizTree --winget AntibodySoftware.WizTree
profilekit ai accept wiztree

:: examine every program of an OEM project that has no rule
profilekit ai discover --from-oemproj MusterPC2.oemproj.json --dry-run
profilekit ai discover --from-oemproj MusterPC2.oemproj.json --only wiztree,ditto

:: with a specific AI (claude-code, codex, copilot, ollama, openrouter)
profilekit ai discover --app WizTree --provider ollama --model qwen4-profilekit

:: use in Claude Desktop
profilekit mcp install
```

All commands: `profilekit help --lang en`.

## Local AI with Ollama

AI discovery is an agent loop with tool calling (up to 30 steps, verification against file
contents, a JSON rule with `redact` and keyfiles). Small models (7–9 B) often give up or call tools
with broken arguments. Recommendation for a 24 GB GPU (e.g. RTX 4090): **`qwen3.8:27b`** (Q4_K_M,
about 18 GB). The Q8 variant (about 30 GB) does not fit completely into video memory and is much
slower.

**Fix the context size:** Win-ProfileKit talks to Ollama through the OpenAI-compatible API (`/v1`),
which cannot set `num_ctx` per request – the model's value applies. `read_file` returns up to 32 KB
per call (max. 128 KB); if the context is too small, Ollama silently drops the beginning, i.e. the
system prompt with the rules. So create a variant of your own:

File `Modelfile`:

```
FROM qwen3.8:27b
PARAMETER num_ctx 65536
```

```bat
ollama pull qwen3.8:27b
ollama create qwen3.8-profilekit -f Modelfile
```

The variant uses the same weights (no extra disk space) and is selected in the GUI or with
`--model qwen3.8-profilekit`.

**Shrink the KV cache** (set before starting Ollama, then restart the Ollama app):

```bat
setx OLLAMA_FLASH_ATTENTION 1
setx OLLAMA_KV_CACHE_TYPE q8_0
```

With this, `qwen3.8-profilekit` runs completely on an RTX 4090 with a 64K context
(`ollama ps` → `100% GPU`). Note: Qwen3.8 thinks before answering by default – more thorough, but
noticeably slower in batch mode across many programs.

**Variant with Qwen4 (`qwen4-profilekit`):** `qwen4:35b-a3b` is an MoE model (35 B parameters, about
3 B of them active per token) in Q4_K_M with about 36 GB plus a 0.9 GB vision projector – so on a 24 GB GPU
part of it stays in system memory. It needs Ollama 0.40.21 or later.

File `Modelfile`:

```
FROM qwen4:35b-a3b
PARAMETER num_ctx 32768
PARAMETER draft_num_predict 0
```

```bat
ollama pull qwen4:35b-a3b
ollama create qwen4-profilekit -f Modelfile
```

`num_ctx 32768` fixes the context at 32K, `draft_num_predict 0` turns off the draft tokens (the base model
sets 4). Measured on an RTX 4090 with `draft_num_predict 2`, output was 25–40 % slower (76–98 instead of
110–137 tokens/s for JSON, text and code); the draft layer also pushed about 14 GiB more into system memory. The variant takes the other values unchanged from the base model: `temperature 1`, `top_k 20`,
`top_p 0.95`, `min_p 0`, `repeat_penalty 1`, `presence_penalty 0`. Select it in the GUI or with
`--model qwen4-profilekit`.

**Timeout:** a single model call may take 300 s by default. For large models with a big context,
raise it under *Settings → Ollama timeout* or with `profilekit ai config --ollama-timeout 900`
(0 = unlimited).

**Video memory:** before a run with Ollama, `ai discover` shows how much video memory is free and which
other programs hold more than 512 MiB of it – close them if you can, a model that has to move parts into
system memory gets much slower. Win-ProfileKit only shows them and never ends a program. After the run it
unloads the model right away instead of keeping it for `OLLAMA_KEEP_ALIVE` (default 5 minutes); turn this
off under *Settings* or with `profilekit ai config --ollama-unload off`, or for one run with
`--keep-loaded`. `profilekit ai unload` (*Settings → Release video memory*) unloads all models at once.

**Start Ollama on demand:** with *Settings → Start Ollama when ProfileKit starts* (or
`profilekit ai config --ollama-autostart on`) the app starts the local Ollama server in the background
(`ollama serve`, no window) if it does not answer – when the app starts and before `ai discover` with
Ollama. If Ollama is already running, nothing happens. It only works for an address on this computer; a
different port is passed on as `OLLAMA_HOST`. `profilekit ai start` (*Settings → Start Ollama*) does the
same once. The server keeps running after Win-ProfileKit is closed.

## OEM script generator

In [OEM-script-gen](https://github.com/dmatrix68-boop/OEM-script-gen), add `profilekit.exe` (from
the CLI package) and `.pkprofile` files on the *Profiles* page. The generator applies the Windows
modules to the Default profile in phase 1 and the profiles in phase 2 to the user of the first
sign-in or to a fixed user – also to accounts from `autounattend.xml` that have never signed in.
For `.pkprofile` files in 7z format, the `7-Zip\` folder from the CLI package must sit next to
`profilekit.exe`; without it, use ZIP profiles.

## Building

.NET 11 SDK, Windows 11 x64:

```bat
dotnet build ProfileKit.sln -c Release
dotnet test tests\ProfileKit.Core.Tests
dotnet publish src\ProfileKit.Cli -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o artifacts\profilekit
```

The GUI (`src/ProfileKit.App`) is not part of `ProfileKit.sln` and builds on Windows only. In
Visual Studio 2026 (workloads “.NET desktop development” or “WinUI application development”, Windows
SDK 10.0.22621) open `ProfileKit.VS.slnx`: it contains all projects including GUI and launcher, and
F5 starts the GUI. A local build places a self-contained `profilekit.exe` next to the GUI, because
the GUI runs its actions through the CLI. The version comes from the last Git tag `vX.Y.Z`
(`Directory.Build.targets`; with commits after the tag or local changes, the About page shows e.g.
`1.7.0+3.g69c320a.dirty`); releases pass `-p:Version=<tag>`. CI
builds on `windows-latest` and runs the unit tests, an integration test (`tools/smoke-test.ps1`:
create users, offline hive, Default profile, VHDX, network source) and GUI startup tests. A tag
`v*` starts `release.yml`, which builds, tests and publishes the release packages as a GitHub
release. The same packages can be built locally with `pwsh tools\build-release.ps1` (into the
`dist` folder in the repository root, ignored by Git; CI attaches it to every run as the artifact
`Win-ProfileKit-dist`; version from the Git tag or `-Version 1.7.1`; unit and GUI startup tests
included, the system-changing integration test only with `-Smoke`). The program icon is an SVG in `assets/icon/`; `node tools/make-icon.js` builds the `.ico`
from it. `tools/readme-screenshots.ps1` (run as administrator) takes the screenshots in
`docs/screenshots/` and replaces user and computer names with sample names.

## Limitations

Passwords, DPAPI-protected data and license activations are not transferred (exception:
keyfiles such as `rarreg.key`). Start menu layout and taskbar pins are not included. With a
network source, machine-wide values are missing while Windows is running there. Details:
[SPEC.md](SPEC.md), section 8.

## License

[Apache License 2.0](LICENSE) · © Dirk Müller

The release packages include [7-Zip](https://www.7-zip.org) (`7z.exe`, `7z.dll`) by Igor Pavlov
under the GNU LGPL with the unRAR restriction; license text in `7-Zip\License.txt`.
