using System.Text.Json;
using ProfileKit.Core.Catalog;
using ProfileKit.Core.Text;
using ProfileKit.Core.Winget;

namespace ProfileKit.Core.Agent;

/// <summary>Ein Paket aus einer Quelle (OEM-Projekt, winget-Export, Inventar).</summary>
public sealed record SourcePackage(string Name, string? WingetId, string Manager = "winget");

/// <summary>Liest Paketlisten für den Stapelmodus von <c>ai discover</c>.</summary>
public static class PackageSources
{
    /// <summary>
    /// Pakete aus einer Projektdatei des OEM-Skriptgenerators (<c>*.oemproj.json</c>, <c>apps.items</c>).
    /// Nur aktivierte Pakete; eine winget-ID gibt es nur für Manager winget mit Quelle winget.
    /// Alle anderen Teile der Datei (z. B. Kontodaten) werden nicht gelesen.
    /// </summary>
    public static IReadOnlyList<SourcePackage> FromOemProject(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        if (!doc.RootElement.TryGetProperty("apps", out var apps) || !apps.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Keine OEM-Projektdatei (apps.items fehlt).");

        var result = new List<SourcePackage>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.False) continue;
            var id = Str(item, "id");
            var name = Str(item, "name") ?? id;
            if (name is null) continue;
            var manager = Str(item, "manager") ?? "winget";
            var source = Str(item, "source") ?? "winget";
            var wingetId = manager.Equals("winget", StringComparison.OrdinalIgnoreCase) && source.Equals("winget", StringComparison.OrdinalIgnoreCase) ? id : null;
            result.Add(new SourcePackage(name, wingetId, manager + (source.Equals(manager, StringComparison.OrdinalIgnoreCase) ? "" : "/" + source)));
        }
        return result;
    }

    public static IReadOnlyList<SourcePackage> FromWingetExport(string json) =>
        WingetExport.Parse(json).Select(p => new SourcePackage(p.Id, p.Id)).ToList();

    public static IReadOnlyList<SourcePackage> FromInventory(IEnumerable<InstalledPackage> packages) =>
        packages.Select(p => new SourcePackage(p.Id, p.Id)).ToList();

    /// <summary>
    /// Liste der Pakete ohne eigene Einstellungen (eine winget-ID oder ein Programmname je Zeile, <c>#</c> leitet Kommentare ein,
    /// <c>*</c> am Ende als Platzhalter, z. B. <c>Microsoft.DotNet.*</c>).
    /// </summary>
    public static IReadOnlyList<string> ParseSkipList(string text) =>
        text.Split('\n')
            .Select(l => (l.Contains('#') ? l[..l.IndexOf('#')] : l).Trim())
            .Where(l => l.Length > 0)
            .ToList();

    /// <summary>
    /// Liste geprüfter und abgelehnter Pakete (<c>rules/rejected.list</c>): Format wie <see cref="ParseSkipList"/>,
    /// der Kommentar hinter dem Eintrag ist die Begründung.
    /// </summary>
    public static IReadOnlyList<RejectedEntry> ParseRejectList(string text) =>
        text.Split('\n')
            .Select(l => l.Trim())
            .Select(l =>
            {
                var hash = l.IndexOf('#');
                var pattern = (hash >= 0 ? l[..hash] : l).Trim();
                var reason = hash >= 0 ? l[(hash + 1)..].Trim() : "";
                return new RejectedEntry(pattern, reason.Length > 0 ? reason : null);
            })
            .Where(e => e.Pattern.Length > 0)
            .ToList();

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString() : null;
}

public enum BatchDecision
{
    /// <summary>Wird von der KI untersucht.</summary>
    Discover,
    /// <summary>Es gibt schon eine Regel.</summary>
    HasRule,
    /// <summary>Es gibt schon einen offenen Vorschlag.</summary>
    HasProposal,
    /// <summary>Laut Liste ohne eigene Einstellungen (Laufzeitumgebungen usw.).</summary>
    NoSettings,
    /// <summary>Die Modul-ID ist schon an ein anderes Programm vergeben.</summary>
    IdConflict,
    /// <summary>Ein früherer Vorschlag wurde geprüft und abgelehnt (<c>rules/rejected.list</c>).</summary>
    Rejected,
    /// <summary>Der Benutzer hat das Programm dauerhaft ignoriert (<see cref="IgnoreList"/>).</summary>
    Ignored,
}

/// <summary>Eintrag aus <c>rules/rejected.list</c>: winget-ID oder Programmname (Platzhalter erlaubt) und Begründung.</summary>
public sealed record RejectedEntry(string Pattern, string? Reason);

public sealed record BatchItem(SourcePackage Package, string ModuleId, BatchDecision Decision, string? Detail = null);

/// <summary>Entscheidet, welche Pakete der Stapelmodus untersucht.</summary>
public static class BatchPlanner
{
    public static IReadOnlyList<BatchItem> Plan(IEnumerable<SourcePackage> packages, RuleCatalog catalog,
        IReadOnlyCollection<string> openProposalIds, IReadOnlyList<string> skipList, bool retryProposals = false,
        IReadOnlyList<RejectedEntry>? rejectedList = null, IReadOnlyList<RejectedEntry>? ignoredList = null)
    {
        var skip = skipList.Select(p => new Paths.Glob(p)).ToList();
        var rejected = (rejectedList ?? Array.Empty<RejectedEntry>()).Select(e => (Glob: new Paths.Glob(e.Pattern), e.Reason)).ToList();
        var ignored = (ignoredList ?? Array.Empty<RejectedEntry>()).Select(e => (Glob: new Paths.Glob(e.Pattern), e.Reason)).ToList();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var plan = new List<BatchItem>();

        foreach (var pkg in packages)
        {
            var key = pkg.WingetId ?? pkg.Name;
            if (!seen.Add(key)) continue;

            var byWinget = pkg.WingetId is null ? null : catalog.FindByWingetId(pkg.WingetId);
            var id = byWinget?.Id ?? ModuleIds.FromName(pkg.Name);

            if (byWinget is not null) { plan.Add(new(pkg, id, BatchDecision.HasRule, byWinget.DisplayName)); continue; }
            // eigene Entscheidung vor den mitgelieferten Listen: ihr Grund ist der, den der Benutzer sehen will
            var ignore = ignored.FirstOrDefault(r => (pkg.WingetId is not null && r.Glob.IsMatch(pkg.WingetId)) || r.Glob.IsMatch(pkg.Name));
            if (ignore.Glob is not null) { plan.Add(new(pkg, id, BatchDecision.Ignored, ignore.Reason)); continue; }
            if (skip.Any(g => (pkg.WingetId is not null && g.IsMatch(pkg.WingetId)) || g.IsMatch(pkg.Name))) { plan.Add(new(pkg, id, BatchDecision.NoSettings)); continue; }
            var reject = rejected.FirstOrDefault(r => (pkg.WingetId is not null && r.Glob.IsMatch(pkg.WingetId)) || r.Glob.IsMatch(pkg.Name));
            if (reject.Glob is not null) { plan.Add(new(pkg, id, BatchDecision.Rejected, reject.Reason)); continue; }

            var byId = catalog.Find(id);
            if (byId is not null)
            {
                // gleiche ID, aber anderes oder unbekanntes Programm: ohne winget-ID gilt die Regel als zuständig
                plan.Add(byId.WingetId is null || pkg.WingetId is null
                    ? new(pkg, id, BatchDecision.HasRule, byId.DisplayName)
                    : new(pkg, id, BatchDecision.IdConflict, $"{byId.Id} = {byId.WingetId}"));
                continue;
            }
            if (!retryProposals && openProposalIds.Contains(id, StringComparer.OrdinalIgnoreCase)) { plan.Add(new(pkg, id, BatchDecision.HasProposal)); continue; }
            plan.Add(new(pkg, id, BatchDecision.Discover));
        }
        return plan;
    }

    /// <summary>Kurzbezeichnung einer Entscheidung, z. B. „→ KI-Suche“.</summary>
    public static string Label(BatchDecision decision) => decision switch
    {
        BatchDecision.Discover => Localizer.T("batch-discover"),
        BatchDecision.HasRule => Localizer.T("batch-hasrule"),
        BatchDecision.HasProposal => Localizer.T("batch-hasproposal"),
        BatchDecision.NoSettings => Localizer.T("batch-nosettings"),
        BatchDecision.Rejected => Localizer.T("batch-rejected"),
        BatchDecision.Ignored => Localizer.T("batch-ignored"),
        _ => Localizer.T("batch-conflict"),
    };

    /// <summary>
    /// Der Plan als Text, wie ihn <c>ai discover --dry-run</c> ausgibt: Kopfzeile mit der Zahl der Pakete in der
    /// Quelle, dann eine Zeile je Paket. CLI und Oberfläche (Protokoll) nutzen dieselbe Ausgabe.
    /// </summary>
    public static IEnumerable<string> Describe(IReadOnlyList<BatchItem> plan, int packageCount)
    {
        yield return Localizer.T("batch-plan", packageCount);
        foreach (var item in plan)
            yield return $"  {Label(item.Decision),-22} {item.ModuleId,-24} {item.Package.WingetId ?? item.Package.Name}{(item.Detail is null ? "" : $"  ({item.Detail})")}";
    }
}
