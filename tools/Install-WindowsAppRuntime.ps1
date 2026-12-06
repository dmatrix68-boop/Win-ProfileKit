<#
.SYNOPSIS
  Prüft, ob die Windows App Runtime (WinUI 3, x64) für Win-ProfileKit vorhanden ist, und installiert sie bei Bedarf.
  Checks whether the Windows App Runtime (WinUI 3, x64) required by Win-ProfileKit is present and installs it if needed.

.DESCRIPTION
  Gehört zum Light-Paket (Win-ProfileKit-<Version>-win-x64-light.zip). Dessen Oberfläche bringt WinUI 3 nicht mit,
  sondern nutzt die installierte Windows App Runtime. Benötigte Version: Parameter oder windowsappruntime.json neben
  diesem Skript (beim Veröffentlichen erzeugt).
  Geladen wird der Installer genau der Windows-App-SDK-Version, gegen die gebaut wurde (-SdkVersion); der Link
  „latest“ eines Kanals zeigt teils auf eine ältere Version und erfüllt dann die Mindestversion nicht.
  Gesucht wird das Framework-Paket Microsoft.WindowsAppRuntime.<Kanal> (x64) für den aktuellen Benutzer. Fehlt es oder
  ist es zu alt, wird der offizielle Installer von Microsoft geladen, die Signatur geprüft und still installiert.
  Administratorrechte sind nicht nötig (ohne sie wird für den aktuellen Benutzer installiert).

  Exitcodes: 0 Runtime vorhanden/installiert, 1 Fehler, 2 Runtime fehlt (nur mit -CheckOnly).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File Install-WindowsAppRuntime.ps1
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File Install-WindowsAppRuntime.ps1 -CheckOnly
#>
[CmdletBinding()]
param(
    [ValidatePattern('^\d+\.\d+$')] [string] $Channel,
    [ValidatePattern('^\d+\.\d+\.\d+\.\d+$')] [string] $MinVersion,
    [ValidatePattern('^\d+\.\d+\.\d+$')] [string] $SdkVersion,
    [switch] $CheckOnly
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$de = (Get-UICulture).TwoLetterISOLanguageName -eq 'de'
function Say([string] $German, [string] $English, [string] $Color = 'Gray') {
    Write-Host ($(if ($de) { $German } else { $English })) -ForegroundColor $Color
}

# Vorgaben aus windowsappruntime.json (vom Build neben das Skript gelegt)
$info = Join-Path $PSScriptRoot 'windowsappruntime.json'
if ((-not $Channel -or -not $MinVersion -or -not $SdkVersion) -and (Test-Path $info)) {
    $json = Get-Content $info -Raw | ConvertFrom-Json
    if (-not $Channel) { $Channel = $json.channel }
    if (-not $MinVersion) { $MinVersion = $json.minVersion }
    if (-not $SdkVersion) { $SdkVersion = $json.sdkVersion }
}
if (-not $Channel) { $Channel = '1.8' }
if (-not $MinVersion) { $MinVersion = '0.0.0.0' }

function Find-Runtime {
    # Appx-Modul: in Windows PowerShell direkt, in PowerShell 7 über die Kompatibilitätsschicht
    if ($PSVersionTable.PSEdition -eq 'Core') { Import-Module Appx -UseWindowsPowerShell -WarningAction SilentlyContinue }
    Get-AppxPackage -Name "Microsoft.WindowsAppRuntime.$Channel" |
        Where-Object { $_.Architecture -eq 'X64' -and [version]$_.Version -ge [version]$MinVersion } |
        Sort-Object { [version]$_.Version } -Descending |
        Select-Object -First 1
}

function Install-Runtime {
    $release = if ($SdkVersion) { $SdkVersion } else { 'latest' }
    $url = "https://aka.ms/windowsappsdk/$Channel/$release/windowsappruntimeinstall-x64.exe"
    $installer = Join-Path $env:TEMP "WindowsAppRuntimeInstall-$Channel-x64.exe"
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        Say "Lade $url …" "Downloading $url …"
        Invoke-WebRequest -Uri $url -OutFile $installer -UseBasicParsing

        $sig = Get-AuthenticodeSignature $installer
        if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') {
            throw "Signatur ungültig / invalid signature ($($sig.Status), $($sig.SignerCertificate.Subject))"
        }

        Say 'Installiere Windows App Runtime (still) …' 'Installing Windows App Runtime (quiet) …'
        $setup = Start-Process -FilePath $installer -ArgumentList '--quiet' -Wait -PassThru
        if ($setup.ExitCode -ne 0) { throw "Installer-Exitcode $($setup.ExitCode)" }
    } catch {
        Say "Installation fehlgeschlagen: $($_.Exception.Message)" "Installation failed: $($_.Exception.Message)" Red
        Say "Manuell installieren: https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads (Windows App Runtime $Channel, x64)" `
            "Install manually: https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads (Windows App Runtime $Channel, x64)" Yellow
        exit 1
    } finally {
        Remove-Item $installer -Force -ErrorAction SilentlyContinue
    }
}

$present = Find-Runtime
if ($present) {
    Say "Windows App Runtime $Channel gefunden: $($present.Version)" "Windows App Runtime $Channel found: $($present.Version)" Green
    exit 0
}

Say "Windows App Runtime $Channel (x64, ab $MinVersion) ist nicht installiert." `
    "Windows App Runtime $Channel (x64, $MinVersion or later) is not installed." Yellow
if ($CheckOnly) { exit 2 }

Install-Runtime

$present = Find-Runtime
if (-not $present) {
    $found = (Get-AppxPackage -Name "Microsoft.WindowsAppRuntime.$Channel" | ForEach-Object { "$($_.Version) $($_.Architecture)" }) -join ', '
    if (-not $found) { $found = '-' }
    Say "Runtime nach der Installation nicht gefunden (vorhanden: $found; benötigt: ab $MinVersion, x64)." `
        "Runtime not found after installation (present: $found; required: $MinVersion or later, x64)." Red
    exit 1
}
Say "Windows App Runtime installiert: $($present.Version)" "Windows App Runtime installed: $($present.Version)" Green
exit 0
