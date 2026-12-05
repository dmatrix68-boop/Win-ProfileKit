namespace ProfileKit.Core.Agent;

/// <summary>
/// Eigene Entscheidung des Benutzers: Programme, die der Stapelmodus dauerhaft überspringt
/// (<c>%LOCALAPPDATA%\Win-ProfileKit\ignored.list</c>). Format wie <c>rules/rejected.list</c>: eine winget-ID
/// oder ein Programmname je Zeile, <c>*</c> als Platzhalter, der Kommentar dahinter ist die Begründung.
/// Liegt bewusst nicht im Katalog: der gehört zum Programm, diese Liste dem Benutzer.
/// </summary>
public static class IgnoreList
{
    public const string Header =
        "# Dauerhaft ignorierte Programme (eigene Entscheidung, Win-ProfileKit).\n" +
        "# Der Stapelmodus von 'profilekit ai discover' überspringt sie. Eine winget-ID oder ein Programmname je Zeile,\n" +
        "# '*' als Platzhalter; der Kommentar hinter dem Eintrag ist die Begründung.\n" +
        "# Entfernen: 'profilekit ai unignore <Eintrag>' oder Oberfläche, Tools → Regel-Editor.\n";

    public static string PathFor(string localAppData) => Path.Combine(localAppData, "Win-ProfileKit", "ignored.list");

    public static IReadOnlyList<RejectedEntry> Load(string path) =>
        File.Exists(path) ? PackageSources.ParseRejectList(File.ReadAllText(path)) : [];

    /// <summary>Trägt ein Programm ein. false, wenn es schon drinsteht.</summary>
    public static bool Add(string path, string pattern, string? reason)
    {
        var text = File.Exists(path) ? File.ReadAllText(path) : string.Empty;
        var updated = AddEntry(text, pattern, reason);
        if (updated == text) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, updated);
        return true;
    }

    /// <summary>Nimmt ein Programm wieder heraus. false, wenn es nicht drinstand.</summary>
    public static bool Remove(string path, string pattern)
    {
        if (!File.Exists(path)) return false;
        var text = File.ReadAllText(path);
        var updated = RemoveEntry(text, pattern);
        if (updated == text) return false;
        File.WriteAllText(path, updated);
        return true;
    }

    /// <summary>Text mit neuem Eintrag (unverändert, wenn das Muster schon vorhanden ist). Leerer Text bekommt den Kopf.</summary>
    public static string AddEntry(string text, string pattern, string? reason)
    {
        pattern = CheckPattern(pattern);
        if (PackageSources.ParseRejectList(text).Any(e => Same(e.Pattern, pattern))) return text;
        reason = reason?.Replace('\r', ' ').Replace('\n', ' ').Trim();
        var line = string.IsNullOrEmpty(reason) ? pattern : $"{pattern,-42} # {reason}";
        if (text.Trim().Length == 0) text = Header + "\n";
        else if (!text.EndsWith('\n')) text += "\n";
        return text + line + "\n";
    }

    /// <summary>Text ohne die Zeilen mit diesem Muster; Kommentare und andere Einträge bleiben, wie sie sind.</summary>
    public static string RemoveEntry(string text, string pattern)
    {
        pattern = pattern.Trim();
        var lines = text.Split('\n');
        var kept = lines.Where(l =>
        {
            var hash = l.IndexOf('#');
            var p = (hash >= 0 ? l[..hash] : l).Trim();
            return p.Length == 0 || !Same(p, pattern);
        }).ToList();
        return kept.Count == lines.Length ? text : string.Join('\n', kept);
    }

    private static string CheckPattern(string pattern)
    {
        pattern = pattern.Trim();
        if (pattern.Length == 0 || pattern.Contains('#') || pattern.Contains('\n') || pattern.Contains('\r'))
            throw new ArgumentException($"Ungültiger Eintrag für die Ignorierliste: '{pattern}'.", nameof(pattern));
        return pattern;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
