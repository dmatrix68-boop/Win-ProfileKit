using ProfileKit.Core.Inventory;
using ProfileKit.Core.Model;

namespace ProfileKit.Core.Packaging;

/// <summary>Ein Modul, das in mehreren Eingangsprofilen vorkommt; nur eines davon kommt ins Ergebnis.</summary>
public sealed record MergeConflict(string ModuleId, string KeptFrom, IReadOnlyList<string> DroppedFrom);

public sealed record MergeResult(ProfileManifest Manifest, IReadOnlyList<MergeConflict> Conflicts);

/// <summary>
/// Führt mehrere Profile zu einem zusammen. Module werden vereinigt; kommt ein Modul mehrfach vor, gewinnt das
/// spätere Profil (oder mit <c>preferFirst</c> das frühere). Jedes Modul behält seine Quelle, damit beim Anwenden die
/// Pfade vom richtigen Benutzerprofil umgeschrieben werden. Inventare werden vereinigt.
/// </summary>
public static class ProfileMerger
{
    /// <param name="inputs">Eingangsprofile mit einer Bezeichnung für Meldungen (z. B. Dateiname).</param>
    /// <param name="target">Leerer Zielordner.</param>
    public static MergeResult Merge(IReadOnlyList<(string Label, ProfilePackage Package)> inputs, ProfilePackage target, string name, bool preferFirst = false)
    {
        if (inputs.Count < 2) throw new ArgumentException("Zum Zusammenführen sind mindestens zwei Profile nötig.", nameof(inputs));
        if (Directory.Exists(target.Root) && Directory.EnumerateFileSystemEntries(target.Root).Any())
            throw new IOException($"Der Zielordner ist nicht leer: {target.Root}");

        var manifests = inputs.Select(i => i.Package.ReadManifest()).ToList();
        var mainSource = manifests[0].Source;

        // Wer liefert welches Modul? Reihenfolge der Module: wie in den Eingängen, erstes Vorkommen zählt
        var order = new List<string>();
        var owners = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < manifests.Count; i++)
        {
            foreach (var m in manifests[i].Modules)
            {
                if (!owners.TryGetValue(m.Id, out var list)) { owners[m.Id] = list = []; order.Add(m.Id); }
                list.Add(i);
            }
        }

        Directory.CreateDirectory(target.Root);
        var entries = new List<ModuleEntry>();
        var conflicts = new List<MergeConflict>();
        foreach (var id in order)
        {
            var candidates = owners[id];
            var winner = preferFirst ? candidates[0] : candidates[^1];
            if (candidates.Count > 1)
                conflicts.Add(new MergeConflict(id, inputs[winner].Label, candidates.Where(c => c != winner).Select(c => inputs[c].Label).ToList()));

            var manifest = manifests[winner];
            var entry = manifest.Modules.First(m => m.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            var source = manifest.SourceOf(entry);
            CopyDirectory(inputs[winner].Package.ModuleDirectory(entry.Id), target.ModuleDirectory(entry.Id));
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
        return new MergeResult(merged, conflicts);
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
