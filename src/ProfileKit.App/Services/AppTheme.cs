using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace ProfileKit.App.Services;

/// <summary>Farbschema der Oberfläche: Systemstandard, Hell oder Dunkel (gespeichert in <see cref="UiSettings.Theme"/>).</summary>
public static class AppTheme
{
    public const string System = "system", Light = "light", Dark = "dark";

    /// <summary>Gespeicherter Wert als einer von <see cref="System"/>, <see cref="Light"/>, <see cref="Dark"/>; Unbekanntes = Systemstandard.</summary>
    public static string Normalize(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        Light => Light,
        Dark => Dark,
        _ => System,
    };

    public static ElementTheme ToElementTheme(string? value) => Normalize(value) switch
    {
        Light => ElementTheme.Light,
        Dark => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };

    /// <summary>Setzt das Schema für den Fensterinhalt und die Titelleiste; wirkt sofort, ohne Neustart.</summary>
    public static void Apply(Window window, string? value)
    {
        var theme = ToElementTheme(value);
        if (window.Content is FrameworkElement root) root.RequestedTheme = theme;
        window.AppWindow.TitleBar.PreferredTheme = theme switch
        {
            ElementTheme.Light => TitleBarTheme.Light,
            ElementTheme.Dark => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };
    }

    /// <summary>Schema, das Dialoge übernehmen müssen: Sie liegen außerhalb des Fensterinhalts und erben es nicht.</summary>
    public static ElementTheme Current(Window window) =>
        window.Content is FrameworkElement root ? root.RequestedTheme : ElementTheme.Default;
}
