<#
  Nimmt die Screenshots der Oberfläche für die READMEs auf (docs/screenshots/<sprache>/<seite>.png).

  Ablauf je Sprache (de, en):
  - setzt in %LOCALAPPDATA%\Win-ProfileKit\ui.json Sprache und Profilordner (die Datei wird
    vorher gesichert und am Ende wiederhergestellt),
  - startet die Oberfläche mit --page <seite>, bringt das Fenster auf eine feste Größe,
  - ersetzt Benutzer- und Rechnernamen: in Eingabefeldern über UI Automation, in festen Texten
    durch Übermalen der Textstelle im Bild (Lage aus UI Automation),
  - speichert das Fenster als PNG.

  Für die Seite "Anwenden" wird vorher ein kleines Demoprofil in $DemoRoot erfasst; dessen
  Quelle (Benutzer, Rechner) wird im Manifest auf die Ersatznamen gesetzt. Am Ende gelöscht.

  Als Administrator ausführen, sonst zeigt die Oberfläche den Hinweis "Ohne Administratorrechte".
  Beispiel:
    dotnet publish src/ProfileKit.App -c Release -r win-x64 -p:Platform=x64 --self-contained -p:Version=1.5.0 -o out\gui
    dotnet publish src/ProfileKit.Cli -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:Version=1.5.0 -o out\gui
    .\tools\readme-screenshots.ps1 -Exe out\gui\profilekit-gui.exe
#>
param(
    [Parameter(Mandatory)] [string] $Exe,
    [string] $OutDir = (Join-Path $PSScriptRoot '..\docs\screenshots'),
    [string[]] $Languages = @('de', 'en'),
    [string[]] $Pages = @('overview', 'capture', 'apply', 'learn', 'ai'),
    [string] $DemoUser = 'Anna',
    [string] $DemoMachine = 'PC-01',
    [string] $DemoRoot = 'D:\Profile',
    [string[]] $DemoModules = @('7zip', 'notepadplusplus', 'powertoys', 'vlc', 'windowsterminal', 'voidtools.everything',
        'windows.theme', 'windows.wallpaper', 'windows.taskbar', 'windows.start', 'windows.mouse', 'windows.explorer'),
    [int] $Width = 1280,
    [int] $Height = 820,
    [int] $Wait = 8
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class PkWin {
    [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hh, bool repaint);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
}
'@
[PkWin]::SetProcessDPIAware() | Out-Null
$U = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]

$exePath = (Resolve-Path $Exe).Path
$exeDir = Split-Path $exePath
$cli = Join-Path $exeDir 'profilekit.exe'
if (-not (Test-Path $cli)) { $cli = Join-Path (Split-Path $exeDir) 'profilekit.exe' }
$OutDir = [IO.Path]::GetFullPath($OutDir)

$realUser = $env:USERNAME
$realMachine = $env:COMPUTERNAME
# Benutzernamen anderer Profile auf diesem Rechner (erscheinen in Auswahllisten)
$otherUsers = Get-ChildItem 'C:\Users' -Directory -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -notin 'Public', 'Default', 'Default User', 'All Users', $realUser } | Select-Object -ExpandProperty Name

function Hide-Names([string] $s) {
    if (-not $s) { return $s }
    $r = $s -ireplace [regex]::Escape($realUser), $DemoUser -ireplace [regex]::Escape($realMachine), $DemoMachine
    $i = 0
    foreach ($o in $otherUsers) { $i++; $r = $r -ireplace "(?<![\w])$([regex]::Escape($o))(?![\w])", ("Ben", "Chris", "Dana", "Emil")[($i - 1) % 4] }
    $r
}
function Test-Secret([string] $s) { $s -and ((Hide-Names $s) -cne $s) }

function Get-All($root) { $root.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition) }

function Set-EditValues($root) {
    foreach ($e in Get-All $root) {
        if ($e.Current.ControlType -ne [System.Windows.Automation.ControlType]::Edit) { continue }
        $vp = $null
        if ($e.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$vp)) {
            $v = $vp.Current.Value
            if (Test-Secret $v) { $vp.SetValue((Hide-Names $v)) }
        }
    }
}

function Invoke-Button($root, [string[]] $names) {
    foreach ($e in Get-All $root) {
        if ($e.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button -and $names -contains $e.Current.Name) {
            $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); return $true
        }
    }
    $false
}

# Ersetzt im Bereich (x, y, w, h) den Text $orig durch $new: Hintergrund und Textfarbe werden aus dem
# Bild gelesen, die Schriftgröße so gewählt, dass $orig in Segoe UI so breit ist wie im Bild.
function Set-RegionText($bmp, $g, [int] $x, [int] $y, [int] $w, [int] $h, [string] $orig, [string] $new) {
    $x = [math]::Max(0, $x); $y = [math]::Max(0, $y)
    $w = [math]::Min($w, $bmp.Width - $x - 1); $h = [math]::Min($h, $bmp.Height - $y - 1)
    if ($w -le 2 -or $h -le 2) { return $false }
    $bg = $bmp.GetPixel($x + 1, $y + 1)
    $minX = [int]::MaxValue; $maxX = -1; $minY = [int]::MaxValue; $maxY = -1; $fg = $bg; $best = 999
    for ($ix = $x; $ix -lt $x + $w; $ix++) { for ($iy = $y; $iy -lt $y + $h; $iy++) {
        $c = $bmp.GetPixel($ix, $iy)
        $d = [math]::Abs($c.R - $bg.R) + [math]::Abs($c.G - $bg.G) + [math]::Abs($c.B - $bg.B)
        if ($d -gt 90) {
            if ($ix -lt $minX) { $minX = $ix }; if ($ix -gt $maxX) { $maxX = $ix }
            if ($iy -lt $minY) { $minY = $iy }; if ($iy -gt $maxY) { $maxY = $iy }
            $l = $c.R + $c.G + $c.B; if ($l -lt $best) { $best = $l; $fg = $c }
        } } }
    if ($maxX -lt 0) { return $false }
    $fmt = [System.Drawing.StringFormat]::GenericTypographic
    $probe = New-Object System.Drawing.Font('Segoe UI', [float]14, [System.Drawing.GraphicsUnit]::Pixel)
    $px = 14 * ($maxX - $minX + 1) / $g.MeasureString($orig, $probe, [System.Drawing.PointF]::Empty, $fmt).Width
    $probe.Dispose()
    $font = New-Object System.Drawing.Font('Segoe UI', [float]$px, [System.Drawing.GraphicsUnit]::Pixel)
    $brushBg = New-Object System.Drawing.SolidBrush $bg
    $brushFg = New-Object System.Drawing.SolidBrush $fg
    $g.FillRectangle($brushBg, $minX - 2, $y, $maxX - $minX + 5, $h)
    # Oberkante der Großbuchstaben auf die Oberkante des Originaltexts legen
    $capTop = $px * ($font.FontFamily.GetCellAscent(0) - 1434) / $font.FontFamily.GetEmHeight(0)   # Segoe UI: Cap-Höhe 1434/2048
    $g.DrawString($new, $font, $brushFg, [float]($minX - 1), [float]($minY - $capTop), $fmt)
    $brushBg.Dispose(); $brushFg.Dispose(); $font.Dispose()
    $true
}

# Übermalt sichtbare Texte und Auswahllisten mit Benutzer-/Rechnernamen und schreibt sie mit Ersatznamen neu.
function Hide-Texts($root, $bmp, $origin, [double] $scale) {
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
    $count = 0
    foreach ($e in Get-All $root) {
        $type = $e.Current.ControlType
        $b = $e.Current.BoundingRectangle
        if ($b.IsEmpty -or $b.Width -le 0) { continue }
        $x = [int]($b.Left - $origin.X); $y = [int]($b.Top - $origin.Y); $w = [int][math]::Ceiling($b.Width); $h = [int][math]::Ceiling($b.Height)
        if ($type -eq [System.Windows.Automation.ControlType]::Text) {
            $name = $e.Current.Name
            if ((Test-Secret $name) -and (Set-RegionText $bmp $g $x $y $w $h $name (Hide-Names $name))) { $count++ }
        }
        elseif ($type -eq [System.Windows.Automation.ControlType]::ComboBox) {
            $sp = $null
            if (-not $e.TryGetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern, [ref]$sp)) { continue }
            $sel = @($sp.Current.GetSelection())
            if ($sel.Count -eq 0) { continue }
            $name = $sel[0].Current.Name
            if (-not (Test-Secret $name)) { continue }
            # Streifen um die Textmitte (ohne Rahmen und ohne den Pfeil rechts); mit Header liegt das
            # Eingabefeld unten
            $mid = if ($h -lt 48 * $scale) { $y + $h / 2 } else { $y + $h - 17 * $scale }
            $band = [int](10 * $scale)
            if (Set-RegionText $bmp $g ($x + 6) ([int]$mid - $band) ($w - [int](40 * $scale)) (2 * $band) $name (Hide-Names $name)) { $count++ }
        }
    }
    $g.Dispose()
    $count
}

function Save-Page([string] $page, [string] $file) {
    $argList = if ($page -eq 'overview') { @() } else { @('--page', $page) }
    $p = if ($argList) { Start-Process $exePath -ArgumentList $argList -PassThru -WorkingDirectory $exeDir }
         else { Start-Process $exePath -PassThru -WorkingDirectory $exeDir }
    try {
        $h = [IntPtr]::Zero
        for ($i = 0; $i -lt 60 -and $h -eq [IntPtr]::Zero; $i++) { Start-Sleep -Milliseconds 500; $p.Refresh(); $h = $p.MainWindowHandle }
        if ($h -eq [IntPtr]::Zero) { throw "Kein Fenster für Seite $page" }
        [PkWin]::ShowWindow($h, 9) | Out-Null
        [PkWin]::MoveWindow($h, 40, 40, $Width, $Height, $true) | Out-Null
        [PkWin]::SetForegroundWindow($h) | Out-Null
        Start-Sleep -Seconds $Wait
        $root = $U::FromHandle($h)
        if ($page -eq 'apply') {
            $box = $root.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($U::AutomationIdProperty, 'ProfileBox')))
            if ($box) { $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue((Join-Path $DemoRoot $DemoUser)) }
            Invoke-Button $root @('Laden', 'Load') | Out-Null
            Start-Sleep -Seconds 2
        }
        Set-EditValues $root
        Start-Sleep -Milliseconds 800
        [PkWin]::SetForegroundWindow($h) | Out-Null
        Start-Sleep -Milliseconds 500
        $r = New-Object PkWin+RECT
        for ($i = 0; $i -lt 20; $i++) {
            [PkWin]::DwmGetWindowAttribute($h, 9, [ref]$r, 16) | Out-Null   # DWMWA_EXTENDED_FRAME_BOUNDS
            if ($r.R - $r.L -gt 100 -and $r.B - $r.T -gt 100) { break }
            Start-Sleep -Milliseconds 500; $p.Refresh(); $h = $p.MainWindowHandle
        }
        if ($r.R - $r.L -le 100) { throw "Fenster für Seite $page hat keine gültige Größe" }
        $bmp = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($r.L, $r.T, 0, 0, $bmp.Size)
        $g.Dispose()
        $n = Hide-Texts $root $bmp ([System.Drawing.Point]::new($r.L, $r.T)) ([PkWin]::GetDpiForWindow($h) / 96.0)
        $bmp.Save($file, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        "{0,-60} {1} x {2}, {3} Text(e) ersetzt" -f $file, ($r.R - $r.L), ($r.B - $r.T), $n
    }
    finally { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
}

$ui = Join-Path $env:LOCALAPPDATA 'Win-ProfileKit\ui.json'
$uiBackup = if (Test-Path $ui) { Get-Content $ui -Raw } else { $null }
$demoCreated = $false
try {
    if ($Pages -contains 'apply') {
        if (Test-Path $DemoRoot) { throw "$DemoRoot gibt es schon – bitte anderen -DemoRoot angeben." }
        $demo = Join-Path $DemoRoot $DemoUser
        $demoCreated = $true
        & $cli capture --out $demo --name $DemoUser --modules ($DemoModules -join ',') | Out-Host
        $mf = Join-Path $demo 'profile.json'
        $m = Get-Content $mf -Raw | ConvertFrom-Json
        $m.source.userName = $DemoUser; $m.source.machine = $DemoMachine
        $m.source.profilePath = "C:\Users\$DemoUser"; $m.source.sid = 'S-1-5-21-0-0-0-1001'
        $m | ConvertTo-Json -Depth 10 | Set-Content $mf -Encoding utf8
    }
    foreach ($lang in $Languages) {
        $dir = Join-Path $OutDir $lang
        New-Item $dir -ItemType Directory -Force | Out-Null
        @{ language = $lang; lastProfileFolder = $DemoRoot; captureOutput = 0 } | ConvertTo-Json | Set-Content $ui -Encoding utf8
        foreach ($page in $Pages) { Save-Page $page (Join-Path $dir "$page.png") }
    }
}
finally {
    if ($null -ne $uiBackup) { Set-Content $ui $uiBackup -Encoding utf8 -NoNewline } else { Remove-Item $ui -ErrorAction SilentlyContinue }
    if ($demoCreated -and (Test-Path $DemoRoot)) { Remove-Item $DemoRoot -Recurse -Force }
}
