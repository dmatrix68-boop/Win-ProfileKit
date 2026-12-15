using ProfileKit.Core.Packaging;

namespace ProfileKit.App.Services;

/// <summary>Einstellungen der Oberfläche (<c>%LOCALAPPDATA%\Win-ProfileKit\ui.json</c>).</summary>
public sealed record UiSettings
{
    public string? Language { get; init; }

    /// <summary>Farbschema: <c>system</c> (Standard), <c>light</c> oder <c>dark</c> – siehe <see cref="AppTheme"/>.</summary>
    public string? Theme { get; init; }
    public string? LastProfileFolder { get; init; }

    /// <summary>Ausgabe beim Erfassen: 0 = Ordner, 1 = Ordner + .pkprofile, 2 = nur .pkprofile.</summary>
    public int CaptureOutput { get; init; }

    /// <summary>.pkprofile mit 7-Zip (7z, maximale Kompression) statt ZIP packen.</summary>
    public bool SevenZip { get; init; }

    /// <summary>Fensterposition und -größe beim letzten Schließen (physische Pixel, normaler Zustand).</summary>
    public WindowPlacement? Window { get; init; }

    /// <summary>Höhe des Protokolltexts in DIPs (per Ziehgriff eingestellt); null = Standard.</summary>
    public double? LogHeight { get; init; }

    /// <summary>Editor für Regeldateien (Programmdatei); null = Notepad++, falls installiert, sonst Notepad.</summary>
    public string? Editor { get; init; }

    public static string Path => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win-ProfileKit", "ui.json");

    public static UiSettings Load()
    {
        try { return File.Exists(Path) ? Json.Read<UiSettings>(Path) : new UiSettings(); }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException) { return new UiSettings(); }
    }

    public void Save() => Json.Write(Path, this);
}

/// <summary>Gespeicherte Fensterlage; bei maximiertem Fenster die Lage vor dem Maximieren.</summary>
public sealed record WindowPlacement(int X, int Y, int Width, int Height, bool Maximized);
