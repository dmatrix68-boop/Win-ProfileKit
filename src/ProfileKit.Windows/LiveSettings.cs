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
                "taskbar" => Broadcast("TraySettings"),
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

    private static int? ReadInt(RegistryKey key, string name) =>
        int.TryParse(key.GetValue(name)?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static bool Broadcast(string? area)
    {
        NativeMethods.SendMessageTimeout(NativeMethods.HWND_BROADCAST, NativeMethods.WM_SETTINGCHANGE, UIntPtr.Zero, area,
            NativeMethods.SMTO_ABORTIFHUNG, 3000, out _);
        return true;
    }
}
