using ProfileKit.Core.Inventory;
using ProfileKit.Core.Model;

namespace ProfileKit.Core.Packaging;

/// <summary>Ein Modul, das in mehreren Eingangsprofilen vorkommt; nur eines davon kommt ins Ergebnis.</summary>
public sealed record MergeConflict(string ModuleId, string KeptFrom, IReadOnlyList<string> DroppedFrom);

/// <param name="Omitted">Module, die in jedem Eingang abgewählt wurden und deshalb fehlen.</param>
public sealed record MergeResult(ProfileManifest Manifest, IReadOnlyList<MergeConflict> Conflicts, IReadOnlyList<string> Omitted);

/// <summary>Ein Modul des Ergebnisses: aus welchem Eingang es kommt und welche Eingänge es ebenfalls (gewählt) hatten.</summary>
public sealed record MergePlanItem(string ModuleId, int Winner, IReadOnlyList<int> Dropped);

/// <summary>Was beim Zusammenführen herauskommt – ohne etwas zu kopieren. Indizes beziehen sich auf die Eingänge (ab 0).</summary>
public sealed record MergePlan(IReadOnlyList<MergePlanItem> Items, IReadOnlyList<string> Omitted);

/// <summary>
/// Abgewählte Module für <c>merge --skip</c>: <c>&lt;Modul&gt;[@&lt;Nr.&gt;]</c>, durch Komma getrennt. Muster mit <c>*</c>
/// sind erlaubt; ohne <c>@&lt;Nr.&gt;</c> gilt die Angabe für alle Eingänge. Nr. ist die Position des Eingangs ab 1.
/// </summary>
public sealed class MergeSkip
{
    private readonly List<(Paths.Glob Pattern, int? Input)> _entries;

    private MergeSkip(List<(Paths.Glob, int?)> entries) => _entries = entries;

    public static MergeSkip None { get; } = new([]);

    /// <exception cref="FormatException">Ungültige Angabe oder Nummer außerhalb von 1..<paramref name="inputCount"/>.</exception>
    public static MergeSkip Parse(string? spec, int inputCount)
    {
        if (string.IsNullOrWhiteSpace(spec)) return None;
        var entries = new List<(Paths.Glob, int?)>();
        foreach (var part in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var at = part.LastIndexOf('@');
            var pattern = at >= 0 ? part[..at].Trim() : part;
            int? input = null;
            if (at >= 0)
            {
                if (!int.TryParse(part[(at + 1)..], out var n) || n < 1 || n > inputCount) throw new FormatException(part);
                input = n - 1;
            }
            if (pattern.Length == 0) throw new FormatException(part);
            entries.Add((new Paths.Glob(pattern), input));
        }
        return new MergeSkip(entries);
    }

    /// <summary>Für die Oberfläche: aus abgewählten Modul-IDs je Eingang (Index ab 0) die Angabe für <c>--skip</c> bilden.</summary>
    public static string Format(IEnumerable<(int Input, string ModuleId)> skipped) =>
        string.Join(",", skipped.Select(s => $"{s.ModuleId}@{s.Input + 1}"));

    /// <param name="input">Eingang, ab 0.</param>
    public bool IsSkipped(int input, string moduleId) =>
        _entries.Any(e => (e.Input is null || e.Input == input) && e.Pattern.IsMatch(moduleId));
}

/// <summary>
/// Führt mehrere Profile zu einem zusammen. Module werden vereinigt; kommt ein Modul mehrfach vor, gewinnt das
/// spätere Profil (oder mit <c>preferFirst</c> das frühere). Abgewählte Module (<see cref="MergeSkip"/>) zählen nicht
/// mit. Jedes Modul behält seine Quelle, damit beim Anwenden die Pfade vom richtigen Benutzerprofil umgeschrieben
/// werden. Inventare werden vereinigt.
/// </summary>
public static class ProfileMerger
{
    /// <summary>Plant das Ergebnis aus den Manifesten der Eingänge (für Vorschau und <see cref="Merge"/>).</summary>
    public static MergePlan Plan(IReadOnlyList<ProfileManifest> manifests, bool preferFirst = false, MergeSkip? skip = null)
    {
        skip ??= MergeSkip.None;
        // Wer liefert welches Modul? Reihenfolge der Module: wie in den Eingängen, erstes Vorkommen zählt
        var order = new List<string>();
        var owners = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < manifests.Count; i++)
        {
            foreach (var m in manifests[i].Modules)
            {
                if (!owners.TryGetValue(m.Id, out var list)) { owners[m.Id] = list = []; order.Add(m.Id); }
                if (!skip.IsSkipped(i, m.Id)) list.Add(i);
            }
        }

        var items = new List<MergePlanItem>();
        var omitted = new List<string>();
        foreach (var id in order)
        {
            var candidates = owners[id];
            if (candidates.Count == 0) { omitted.Add(id); continue; }
            var winner = preferFirst ? candidates[0] : candidates[^1];
            items.Add(new MergePlanItem(id, winner, candidates.Where(c => c != winner).ToList()));
        }
        return new MergePlan(items, omitted);
    }

    /// <param name="inputs">Eingangsprofile mit einer Bezeichnung für Meldungen (z. B. Dateiname).</param>
    /// <param name="target">Leerer Zielordner.</param>
    public static MergeResult Merge(IReadOnlyList<(string Label, ProfilePackage Package)> inputs, ProfilePackage target, string name,
        bool preferFirst = false, MergeSkip? skip = null)
    {
        if (inputs.Count < 2) throw new ArgumentException("Zum Zusammenführen sind mindestens zwei Profile nötig.", nameof(inputs));
        if (Directory.Exists(target.Root) && Directory.EnumerateFileSystemEntries(target.Root).Any())
            throw new IOException($"Der Zielordner ist nicht leer: {target.Root}");

        var manifests = inputs.Select(i => i.Package.ReadManifest()).ToList();
        var mainSource = manifests[0].Source;
        var plan = Plan(manifests, preferFirst, skip);
        if (plan.Items.Count == 0) throw new ArgumentException("Es ist kein Modul ausgewählt.", nameof(skip));

        Directory.CreateDirectory(target.Root);
        var entries = new List<ModuleEntry>();
        var conflicts = new List<MergeConflict>();
        foreach (var item in plan.Items)
        {
            if (item.Dropped.Count > 0)
                conflicts.Add(new MergeConflict(item.ModuleId, inputs[item.Winner].Label, item.Dropped.Select(c => inputs[c].Label).ToList()));

            var manifest = manifests[item.Winner];
            var entry = manifest.Modules.First(m => m.Id.Equals(item.ModuleId, StringComparison.OrdinalIgnoreCase));
            var source = manifest.SourceOf(entry);
            CopyDirectory(inputs[item.Winner].Package.ModuleDirectory(entry.Id), target.ModuleDirectory(entry.Id));
            entries.Add(entry with { Source = SameSource(source, mainSource) ? null : source });
        }

        var merged = new ProfileManifest
        {
            Name = name,
            Description = "Zusammengeführt aus: " + string.Join(", ", inputs.Select(i => i.Label)),
            ToolVersion = manifests[0].ToolVersion,
            Source = mainSource,
            Modules = entries,
        };
        target.WriteManifest(merged);
        MergeInventories(inputs.Select(i => MachineInventory.TryRead(i.Package)).Where(x => x is not null).ToList()!)?.Write(target);
        return new MergeResult(merged, conflicts, plan.Omitted);
    }

    private static bool SameSource(SourceInfo a, SourceInfo b) =>
        string.Equals(a.ProfilePath, b.ProfilePath, StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.Machine, b.Machine, StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.UserName, b.UserName, StringComparison.OrdinalIgnoreCase);

    private static MachineInventory? MergeInventories(IReadOnlyList<MachineInventory> inventories)
    {
        if (inventories.Count == 0) return null;
        return new MachineInventory
        {
            Machine = string.Join(" + ", inventories.Select(i => i.Machine).Distinct(StringComparer.OrdinalIgnoreCase)),
            UserName = string.Join(" + ", inventories.Select(i => i.UserName).Distinct(StringComparer.OrdinalIgnoreCase)),
            Winget = inventories.SelectMany(i => i.Winget).GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.Last()).ToList(),
            Programs = inventories.SelectMany(i => i.Programs).GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.Last()).ToList(),
        };
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, dir)));
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(destination, Path.GetRelativePath(source, file)), overwrite: true);
    }
}
