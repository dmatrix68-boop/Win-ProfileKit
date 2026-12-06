namespace ProfileKit.Core.Paths;

/// <summary>
/// Auswahl eines freien Laufwerksbuchstabens, z. B. für ein eingebundenes Image. Welche Buchstaben belegt sind, ermittelt
/// die Windows-Schicht; hier steht nur die Auswahl, damit sie ohne Windows testbar ist.
/// </summary>
public static class DriveLetters
{
    /// <summary>Buchstaben, die vergeben werden dürfen: D–Z (A/B sind Diskettenlaufwerken vorbehalten, C ist das System).</summary>
    public static IEnumerable<char> Candidates => Enumerable.Range('D', 'Z' - 'D' + 1).Select(c => (char)c);

    /// <summary>
    /// Freie Buchstaben in der Reihenfolge, in der sie probiert werden: zuerst solche, die weder belegt noch reserviert sind,
    /// danach – falls nötig – nur reservierte (z. B. gemerkte Buchstaben gerade abgezogener Datenträger).
    /// </summary>
    /// <param name="inUse">Gerade belegt (Volumes, Netzlaufwerke, subst) – werden nie geliefert.</param>
    /// <param name="reserved">Von Windows für bekannte, gerade nicht angeschlossene Datenträger gemerkt.</param>
    public static IReadOnlyList<char> Free(IEnumerable<char> inUse, IEnumerable<char> reserved)
    {
        var used = new HashSet<char>(inUse.Select(char.ToUpperInvariant));
        var kept = new HashSet<char>(reserved.Select(char.ToUpperInvariant));
        var free = Candidates.Where(c => !used.Contains(c)).ToList();
        return free.Where(c => !kept.Contains(c)).Concat(free.Where(kept.Contains)).ToList();
    }

    /// <summary>Buchstabe aus <c>D:</c>, <c>D:\</c> oder <c>\DosDevices\D:</c>; sonst null.</summary>
    public static char? Parse(string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        var p = name.Trim().TrimEnd('\\');
        const string dosDevices = @"\DosDevices\";
        if (p.StartsWith(dosDevices, StringComparison.OrdinalIgnoreCase)) p = p[dosDevices.Length..];
        if (p.Length == 1 && char.IsAsciiLetter(p[0])) return char.ToUpperInvariant(p[0]);
        return p.Length == 2 && p[1] == ':' && char.IsAsciiLetter(p[0]) ? char.ToUpperInvariant(p[0]) : null;
    }
}
