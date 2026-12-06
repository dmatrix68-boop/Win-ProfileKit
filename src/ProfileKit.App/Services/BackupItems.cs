using ProfileKit.Core.Backup;
using ProfileKit.Windows;

namespace ProfileKit.App.Services;

/// <summary>
/// Übergabe von „Erfassen → Backup-Job erstellen“ an die Seite Tools → Backup: die dort angekreuzten Module und
/// Vorschläge für Name, Ziel und Format.
/// </summary>
public sealed record BackupDraft(IReadOnlyList<string> Modules, string Name, string Target, BackupFormat Format)
{
    /// <summary>Zuletzt aus „Erfassen“ übergebene Auswahl (bleibt erhalten, um sie in einen vorhandenen Job zu übernehmen).</summary>
    public static BackupDraft? Pending { get; set; }

    /// <summary>true, solange die Seite die Übergabe noch nicht als neuen Job ins Formular geladen hat.</summary>
    public static bool IsNew { get; set; }
}

/// <summary>Zeile der Liste „Backup-Jobs“ (nur Anzeige; Aktionen wirken auf die gewählte Zeile).</summary>
public sealed class BackupJobItem
{
    public required BackupTaskEntry Entry { get; init; }
    public required string Title { get; init; }
    public required string Line1 { get; init; }
    public required string Line2 { get; init; }
    public required string Line3 { get; init; }

    /// <summary>Hinweis in Warnfarbe (letzter Lauf fehlgeschlagen, Programm fehlt …); leer = keiner.</summary>
    public string Warning { get; init; } = string.Empty;

    public bool HasWarning => Warning.Length > 0;
}
