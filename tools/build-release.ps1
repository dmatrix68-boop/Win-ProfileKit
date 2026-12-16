<#
.SYNOPSIS
  Baut die Release-Pakete wie ein GitHub-Release – lokal oder im Release-Workflow (release.yml).
  Builds the release packages exactly like a GitHub release – locally or in the release workflow.

.DESCRIPTION
  Ergebnis im Ordner dist\ im Repo-Root (wie bei ExplorerTabUtility; per .gitignore ausgenommen):
    Win-ProfileKit-<Version>-win-x64.zip        Oberfläche + CLI, self-contained (empfohlen)
    Win-ProfileKit-<Version>-win-x64-light.zip  Oberfläche + CLI ohne Runtimes: nutzt die installierte .NET-11-Runtime
                                                und Windows App Runtime (WinUI 3); der Starter installiert sie bei Bedarf
    profilekit-cli-<Version>-win-x64.zip        nur CLI + Regelkatalog, self-contained (OEM-Lauf)
    SHA256SUMS.txt
  Zwischenstände (entpackte Pakete) in <ArtifactsDir>\out (Standard: artifacts\release\out).
  Die CI (build.yml) baut die Pakete bei jedem Push und Pull Request mit diesem Skript und hängt dist\ als
  Artefakt an den Lauf; release.yml veröffentlicht denselben Ordner als GitHub-Release.

  Version: -Version oder der letzte Git-Tag vX.Y.Z. Liegen Commits nach dem Tag oder Änderungen vor, heißen die
  Dateien z. B. …-1.7.0-dev.3.g69c320a.dirty-… (die Programme selbst tragen dann Version 1.7.0, siehe
  Directory.Build.targets).

  7-Zip (7z.exe, 7z.dll, License.txt; LGPL) liegt in allen drei Paketen im Ordner 7-Zip\ neben profilekit.exe,
  damit .pkprofile im 7z-Format überall gelesen und geschrieben werden können. Quelle: -SevenZipDir
  (Standard: die installierte 64-Bit-Version unter %ProgramFiles%\7-Zip).

  Prüfungen: Unit-Tests, Paket-Layout, Starttests der Oberfläche (-SkipTests / -SkipGuiTest zum Abschalten).
  Der Integrationstest (tools\smoke-test.ps1) läuft nur mit -Smoke: Er braucht Administratorrechte und legt
  Benutzer an – nur auf Wegwerf-Systemen (CI-Runner, Test-VM).

.EXAMPLE
  pwsh tools\build-release.ps1
.EXAMPLE
  pwsh tools\build-release.ps1 -Version 1.7.1 -SkipGuiTest
#>
[CmdletBinding()]
param(
    [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')] [string] $Version,
    [string] $OutDir = (Split-Path $PSScriptRoot),
    [string] $ArtifactsDir = (Join-Path (Split-Path $PSScriptRoot) 'artifacts\release'),
    [switch] $SkipTests,
    [switch] $SkipGuiTest,
    [switch] $Smoke,
    [string] $SevenZipDir = (Join-Path $env:ProgramFiles '7-Zip')
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
Push-Location $root
try {
    function Step([string] $Text) { Write-Host "`n=== $Text" -ForegroundColor Cyan }
    function Invoke-Native([string] $Exe, [string[]] $Arguments) {
        & $Exe @Arguments
        if ($LASTEXITCODE -ne 0) { throw "$Exe $($Arguments -join ' '): Exitcode $LASTEXITCODE" }
    }

    # ---- Version: vorgegeben (Release) oder aus dem letzten Git-Tag (lokal)
    $versionArgs = @()
    if ($Version) {
        $label = $Version
        $versionArgs = @("-p:Version=$Version")
    }
    else {
        $describe = (git --no-optional-locks describe --tags --match 'v[0-9]*' --long --dirty 2>$null)
        if ($LASTEXITCODE -ne 0 -or $describe -notmatch '^v(\d+\.\d+\.\d+)-(\d+)-g([0-9a-f]+)(-dirty)?$') {
            throw 'Kein Git-Tag vX.Y.Z gefunden – Version mit -Version angeben.'
        }
        $label = $Matches[1]
        # nach dem Tag weitergebaut oder Änderungen offen: Abstand und Commit im Dateinamen
        if ($Matches[2] -ne '0' -or $Matches[4]) { $label += "-dev.$($Matches[2]).g$($Matches[3])" }
        if ($Matches[4]) { $label += '.dirty' }
    }
    Write-Host "Version: $label" -ForegroundColor Green

    $out = Join-Path $ArtifactsDir 'out'
    $dist = Join-Path $OutDir 'dist'
    foreach ($d in $out, $dist) { if (Test-Path $d) { Remove-Item $d -Recurse -Force } }
    New-Item $out, $dist -ItemType Directory -Force | Out-Null
    $sc = Join-Path $out 'sc'; $fd = Join-Path $out 'fd'; $cli = Join-Path $out 'cli'; $launcher = Join-Path $out 'launcher'

    # 7-Zip zum Mitliefern: 7z.exe braucht 7z.dll; License.txt gehört zur LGPL
    $sevenZipFiles = '7z.exe', '7z.dll', 'License.txt' | ForEach-Object { Join-Path $SevenZipDir $_ }
    $missing = $sevenZipFiles | Where-Object { -not (Test-Path $_) }
    if ($missing) { throw "7-Zip fehlt ($($missing -join ', ')) – installieren (winget install 7zip.7zip) oder -SevenZipDir angeben." }
    function Add-SevenZip([string] $Package) {
        $target = New-Item (Join-Path $Package '7-Zip') -ItemType Directory -Force
        Copy-Item $sevenZipFiles $target
    }

    if (-not $SkipTests) {
        Step 'Unit-Tests'
        Invoke-Native dotnet (@('test', 'tests/ProfileKit.Core.Tests', '-c', 'Release', '--logger', 'console;verbosity=minimal') + $versionArgs)
    }

    # Paket-Layout: im Root nur profilekit-gui.exe (Starter, .NET Framework 4.8), profilekit.exe (CLI) und rules\;
    # die Oberfläche liegt mit allen Abhängigkeiten in app\.
    Step 'Starter'
    Invoke-Native dotnet (@('publish', 'src/ProfileKit.Launcher', '-c', 'Release', '-o', $launcher) + $versionArgs)

    Step '1) self-contained (Oberfläche + CLI) – läuft ohne installierte .NET-Runtime'
    Invoke-Native dotnet (@('publish', 'src/ProfileKit.App', '-c', 'Release', '-r', 'win-x64', '-p:Platform=x64', '--self-contained', '-o', "$sc\app") + $versionArgs)
    Invoke-Native dotnet (@('publish', 'src/ProfileKit.Cli', '-c', 'Release', '-r', 'win-x64', '--self-contained', '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:DebugType=none', '-o', $sc) + $versionArgs)
    Remove-Item "$sc\app\rules" -Recurse
    Copy-Item "$launcher\profilekit-gui.exe" $sc
    Add-SevenZip $sc

    Step 'Nur CLI (self-contained, für den OEM-Lauf)'
    New-Item $cli -ItemType Directory | Out-Null
    Copy-Item "$sc\profilekit.exe" $cli
    Copy-Item "$sc\rules" "$cli\rules" -Recurse
    Add-SevenZip $cli

    Step '2) Light (Oberfläche + CLI) – ohne Runtimes: .NET 11 und Windows App Runtime (WinUI 3) kommen vom System'
    Invoke-Native dotnet (@('publish', 'src/ProfileKit.App', '-c', 'Release', '-r', 'win-x64', '-p:Platform=x64', '--no-self-contained',
        '-p:WindowsAppSDKSelfContained=false', '-o', "$fd\app") + $versionArgs)
    Invoke-Native dotnet (@('publish', 'src/ProfileKit.Cli', '-c', 'Release', '-r', 'win-x64', '--no-self-contained', '-p:PublishSingleFile=true',
        '-p:DebugType=none', '-o', $fd) + $versionArgs)
    Remove-Item "$fd\app\rules" -Recurse
    Copy-Item tools/Install-DotNetRuntime.ps1, tools/Install-WindowsAppRuntime.ps1 "$fd\app"
    # ohne mitgelieferte WinUI-3-Runtime, dafür mit Angabe der benötigten Version für den Starter
    if (Test-Path "$fd\app\Microsoft.ui.xaml.dll") { throw 'Light-Paket enthält WinUI 3 (Microsoft.ui.xaml.dll)' }
    if (-not (Test-Path "$fd\app\windowsappruntime.json")) { throw 'Light-Paket: windowsappruntime.json fehlt' }
    Copy-Item "$launcher\profilekit-gui.exe" $fd
    Add-SevenZip $fd

    Step 'Paket-Layout (im Root nur .exe, 7-Zip dabei)'
    foreach ($d in $sc, $fd, $cli) {
        $loose = Get-ChildItem $d -File | Where-Object Extension -ne '.exe'
        if ($loose) { throw "${d}: Dateien im Root: $($loose.Name -join ', ')" }
        if (-not (Test-Path "$d\7-Zip\7z.dll")) { throw "${d}: 7-Zip fehlt" }
        "$(Split-Path $d -Leaf): " + ((Get-ChildItem $d).Name -join ', ')
    }

    if ($Smoke) {
        Step 'Integrationstest CLI (verändert das System!)'
        & ./tools/smoke-test.ps1 -Exe "$sc\profilekit.exe"
        if ($LASTEXITCODE -ne 0) { throw "smoke-test.ps1: Exitcode $LASTEXITCODE" }
    }

    if (-not $SkipGuiTest) {
        Step 'Starttest Oberfläche über den Starter (self-contained)'
        & ./tools/gui-startup-test.ps1 -Exe "$sc\profilekit-gui.exe" -Launcher
        if ($LASTEXITCODE -ne 0) { throw "gui-startup-test.ps1 (self-contained): Exitcode $LASTEXITCODE" }

        Step 'Starttest Oberfläche über den Starter + Runtime-Prüfung (Light)'
        Invoke-Native powershell.exe @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "$fd\app\Install-DotNetRuntime.ps1", '-CheckOnly')
        # installiert die Windows App Runtime, falls sie fehlt (CI-Runner) – prüft damit auch den Installer
        Invoke-Native powershell.exe @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "$fd\app\Install-WindowsAppRuntime.ps1")
        & "$fd\profilekit.exe" help --lang en | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "profilekit.exe (Light): Exitcode $LASTEXITCODE" }
        & ./tools/gui-startup-test.ps1 -Exe "$fd\profilekit-gui.exe" -Launcher
        if ($LASTEXITCODE -ne 0) { throw "gui-startup-test.ps1 (Light): Exitcode $LASTEXITCODE" }
    }

    Step 'Pakete'
    Compress-Archive "$sc\*" (Join-Path $dist "Win-ProfileKit-$label-win-x64.zip")
    Compress-Archive "$fd\*" (Join-Path $dist "Win-ProfileKit-$label-win-x64-light.zip")
    Compress-Archive "$cli\*" (Join-Path $dist "profilekit-cli-$label-win-x64.zip")
    Get-ChildItem $dist -Filter *.zip | ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower())  $($_.Name)" } |
        Set-Content (Join-Path $dist 'SHA256SUMS.txt') -Encoding ascii
    Get-ChildItem $dist | ForEach-Object { '{0,-56} {1,8:N1} MB' -f $_.Name, ($_.Length / 1MB) }
    Write-Host "`nFertig: $dist" -ForegroundColor Green
}
finally { Pop-Location }
