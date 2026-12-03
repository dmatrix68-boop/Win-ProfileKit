using System.Globalization;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace ProfileKit.Windows;

/// <summary>
/// Aktiviert frisch geschriebene Einstellungen für den angemeldeten Benutzer, ohne Abmelden.
/// Nur sinnvoll, wenn das Ziel der aktuelle Benutzer ist.
/// </summary>
[SupportedOSPlatform("windows")]
public static class LiveSettings
{
    /// <summary>Führt die <c>postApply</c>-Hinweise aus; liefert die tatsächlich angewendeten.</summary>
    public static IReadOnlyList<string> Apply(IEnumerable<string> hints)
    {
        var applied = new List<string>();
        foreach (var hint in hints.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var ok = hint.ToLowerInvariant() switch
            {
                "mouse" => ApplyMouse(),
                "cursor" => ApplyCursor(),
                "theme" => Broadcast("ImmersiveColorSet"),
                "explorer" => Broadcast(null) && Broadcast("TraySettings"),
                "taskbar" => ApplyTaskbarAutoHide() | Broadcast("TraySettings"),
                "wallpaper" => ApplyWallpaper(),
                "fonts" => ApplyFonts(),
                _ => false,
            };
            if (ok) applied.Add(hint);
        }
        return applied;
    }

    private const uint Flags = NativeMethods.SPIF_UPDATEINIFILE | NativeMethods.SPIF_SENDCHANGE;

    private static bool ApplyMouse()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Mouse");
        if (key is null) return false;

        if (ReadInt(key, "MouseSensitivity") is { } speed and >= 1 and <= 20)
            NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETMOUSESPEED, 0, new IntPtr(speed), Flags);

        if (ReadInt(key, "DoubleClickSpeed") is { } dbl and > 0)
            NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETDOUBLECLICKTIME, (uint)dbl, IntPtr.Zero, Flags);

        // Zeigerbeschleunigung ("Zeigerpräzision verbessern"): MouseThreshold1/2 + MouseSpeed
        if (ReadInt(key, "MouseThreshold1") is { } t1 && ReadInt(key, "MouseThreshold2") is { } t2 && ReadInt(key, "MouseSpeed") is { } accel)
            NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETMOUSE, 0, [t1, t2, accel], Flags);

        if (ReadInt(key, "SwapMouseButtons") is { } swap and (0 or 1))
            NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETMOUSEBUTTONSWAP, (uint)swap, IntPtr.Zero, Flags);

        // Mausrad: Zeilen je Raste (-1 = ganze Seite, WHEEL_PAGESCROLL) und Zeichen beim seitlichen Scrollen.
        // MouseWheelRouting und ReverseMouseWheelDirection wirken erst nach der Anmeldung.
        using var desktop = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
        if (desktop is not null)
        {
            if (ReadInt(desktop, "WheelScrollLines") is { } lines and >= -1)
                NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETWHEELSCROLLLINES, unchecked((uint)lines), IntPtr.Zero, Flags);
            if (ReadInt(desktop, "WheelScrollChars") is { } chars and >= 0)
                NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETWHEELSCROLLCHARS, (uint)chars, IntPtr.Zero, Flags);
        }
        return true;
    }

    private static bool ApplyCursor()
    {
        using (var mouse = Registry.CurrentUser.OpenSubKey(@"Control Panel\Mouse"))
        {
            if (mouse is not null && ReadInt(mouse, "MouseTrails") is { } trails and >= 0)
                NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETMOUSETRAILS, (uint)trails, IntPtr.Zero, Flags);
        }

        // UserPreferencesMask: Bit 13 = Zeigerschatten, Bit 14 = Mausanzeige mit Strg (Byte 1, 0x20 bzw. 0x40)
        using (var desktop = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"))
        {
            if (desktop?.GetValue("UserPreferencesMask") is byte[] { Length: > 1 } mask)
            {
                NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETCURSORSHADOW, 0, new IntPtr((mask[1] & 0x20) != 0 ? 1 : 0), Flags);
                NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETMOUSESONAR, 0, new IntPtr((mask[1] & 0x40) != 0 ? 1 : 0), Flags);
            }
        }

        // Zeigerbilder und CursorBaseSize neu aus HKCU\Control Panel\Cursors laden.
        // Touch-Anzeige (ContactVisualization) wirkt erst nach der Anmeldung.
        NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETCURSORS, 0, IntPtr.Zero, Flags);
        return true;
    }

    /// <summary>
    /// Setzt den Hintergrund aus HKCU\Control Panel\Desktop\Wallpaper. Fehlt das Bild (lag beim Quellbenutzer
    /// außerhalb der erfassten Pfade), wird die mitgenommene Kopie TranscodedWallpaper verwendet.
    /// </summary>
    private static bool ApplyWallpaper()
    {
        using var desktop = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
        if (desktop is null) return false;

        using (var colors = Registry.CurrentUser.OpenSubKey(@"Control Panel\Colors"))
        {
            var rgb = (colors?.GetValue("Background") as string)?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (rgb is { Length: 3 } && rgb.All(p => byte.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)))
            {
                var color = byte.Parse(rgb[0], CultureInfo.InvariantCulture)
                    | byte.Parse(rgb[1], CultureInfo.InvariantCulture) << 8
                    | byte.Parse(rgb[2], CultureInfo.InvariantCulture) << 16;
                NativeMethods.SetSysColors(1, [NativeMethods.COLOR_DESKTOP], [color]);
            }
        }

        var wallpaper = Environment.ExpandEnvironmentVariables(desktop.GetValue("Wallpaper") as string ?? string.Empty);
        if (wallpaper.Length > 0 && !File.Exists(wallpaper))
        {
            var themes = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Themes");
            var transcoded = Path.Combine(themes, "TranscodedWallpaper");
            if (!File.Exists(transcoded)) return false;
            wallpaper = Path.Combine(themes, "ProfileKit-Hintergrund.jpg");
            File.Copy(transcoded, wallpaper, overwrite: true);
        }
        // Leerer Pfad = kein Bild, nur Volltonfarbe. WallpaperStyle/TileWallpaper liest Windows dabei aus der Registry.
        return NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETDESKWALLPAPER, 0, wallpaper, Flags);
    }

    /// <summary>Lädt die für den Benutzer angemeldeten Schriften in die laufende Sitzung.</summary>
    private static bool ApplyFonts()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows NT\CurrentVersion\Fonts");
        if (key is null) return false;
        foreach (var name in key.GetValueNames())
        {
            if (key.GetValue(name) is string path && Path.IsPathRooted(path) && File.Exists(path))
                NativeMethods.AddFontResourceEx(path, 0, IntPtr.Zero);
        }
        NativeMethods.SendMessageTimeout(NativeMethods.HWND_BROADCAST, NativeMethods.WM_FONTCHANGE, UIntPtr.Zero, null,
            NativeMethods.SMTO_ABORTIFHUNG, 3000, out _);
        return true;
    }

    /// <summary>„Taskleiste automatisch ausblenden“ aus StuckRects3 (Byte 8, Bit 0) an Explorer übergeben.</summary>
    private static bool ApplyTaskbarAutoHide()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3");
        if (key?.GetValue("Settings") is not byte[] { Length: > 8 } settings) return false;
        var data = new NativeMethods.APPBARDATA
        {
            cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.APPBARDATA>(),
            hWnd = NativeMethods.FindWindow("Shell_TrayWnd", null),
            lParam = new IntPtr((settings[8] & 0x01) != 0 ? NativeMethods.ABS_AUTOHIDE : NativeMethods.ABS_ALWAYSONTOP),
        };
        NativeMethods.SHAppBarMessage(NativeMethods.ABM_SETSTATE, ref data);
        return true;
    }

    private static int? ReadInt(RegistryKey key, string name) =>
        int.TryParse(key.GetValue(name)?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static bool Broadcast(string? area)
    {
        NativeMethods.SendMessageTimeout(NativeMethods.HWND_BROADCAST, NativeMethods.WM_SETTINGCHANGE, UIntPtr.Zero, area,
            NativeMethods.SMTO_ABORTIFHUNG, 3000, out _);
        return true;
    }
}
