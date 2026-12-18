using ProfileKit.Core.Agent;
using ProfileKit.Core.Catalog;

namespace ProfileKit.Core.Tests;

public class BatchDiscoveryTests
{
    private const string OemProject = """
        {
          "formatVersion": 2,
          "apps": { "items": [
            { "uid": "1", "enabled": true,  "id": "7zip.7zip", "name": "7-Zip", "version": "26.02", "source": "winget", "manager": "winget", "args": "" },
            { "uid": "2", "enabled": true,  "id": "AntibodySoftware.WizTree", "name": "WizTree", "source": "winget", "manager": "winget" },
            { "uid": "3", "enabled": true,  "id": "Contoso.PhotoTool", "name": "Contoso PhotoTool", "source": "winget", "manager": "winget" },
            { "uid": "4", "enabled": true,  "id": "Microsoft.DotNet.DesktopRuntime.10", "name": ".NET Desktop Runtime 10", "source": "winget", "manager": "winget" },
            { "uid": "5", "enabled": false, "id": "Disabled.App", "name": "Deaktiviert", "source": "winget", "manager": "winget" },
            { "uid": "6", "enabled": true,  "id": "9ND14WHFRGSX", "name": "Modern Winver", "source": "msstore", "manager": "winget" },
            { "uid": "7", "enabled": true,  "id": "rustdesk.install", "name": "Rustdesk", "source": "community", "manager": "chocolatey" },
            { "uid": "8", "enabled": true,  "id": "Contoso.Burner", "name": "Contoso Burner", "source": "winget", "manager": "winget" },
            { "uid": "9", "enabled": true,  "id": "Other.SevenZip", "name": "7zip", "source": "winget", "manager": "winget" }
          ] },
          "answer": { "account": { "accounts": [ { "name": "x", "password": "nicht-lesen" } ] } }
        }
        """;

    private static RuleCatalog Catalog => RuleCatalog.Load(Path.Combine(AppContext.BaseDirectory, "rules"));

    private static IReadOnlyList<string> Skip =>
        PackageSources.ParseSkipList(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "rules", "no-settings.list")));

    [Fact]
    public void Reads_enabled_packages_and_winget_ids_only_for_winget_source()
    {
        var packages = PackageSources.FromOemProject(OemProject);
        Assert.Equal(8, packages.Count);                                   // deaktiviertes Paket fehlt
        Assert.Null(packages.Single(p => p.Name == "Modern Winver").WingetId);   // msstore
        Assert.Null(packages.Single(p => p.Name == "Rustdesk").WingetId);        // chocolatey
        Assert.Equal("chocolatey/community", packages.Single(p => p.Name == "Rustdesk").Manager);
        Assert.Equal("Contoso.PhotoTool", packages.Single(p => p.Name == "Contoso PhotoTool").WingetId);
    }

    [Fact]
    public void Plans_only_programs_without_rule_proposal_or_skip_entry()
    {
        var plan = BatchPlanner.Plan(PackageSources.FromOemProject(OemProject), Catalog, ["contosoburner"], Skip)
            .ToDictionary(i => i.Package.Name);

        Assert.Equal(BatchDecision.HasRule, plan["7-Zip"].Decision);
        Assert.Equal(BatchDecision.HasRule, plan["WizTree"].Decision);
        Assert.Equal("wiztree", plan["WizTree"].ModuleId);
        Assert.Equal(BatchDecision.Discover, plan["Contoso PhotoTool"].Decision);
        Assert.Equal("contosophototool", plan["Contoso PhotoTool"].ModuleId);
        Assert.Equal(BatchDecision.NoSettings, plan[".NET Desktop Runtime 10"].Decision);
        Assert.Equal(BatchDecision.HasProposal, plan["Contoso Burner"].Decision);
        Assert.Equal(BatchDecision.HasRule, plan["Rustdesk"].Decision);          // ID "rustdesk" ohne winget-ID → Katalogregel zuständig
        Assert.Equal(BatchDecision.NoSettings, plan["Modern Winver"].Decision);  // Store-Paket, per Name übersprungen
        Assert.Equal(BatchDecision.IdConflict, plan["7zip"].Decision);           // gleiche ID, andere winget-ID

        var retry = BatchPlanner.Plan(PackageSources.FromOemProject(OemProject), Catalog, ["contosoburner"], Skip, retryProposals: true);
        Assert.Equal(BatchDecision.Discover, retry.Single(i => i.Package.Name == "Contoso Burner").Decision);
    }

    [Fact]
    public void Skip_list_supports_comments_and_wildcards()
    {
        var list = PackageSources.ParseSkipList("# Kommentar\nMicrosoft.DotNet.*  # Runtimes\n\n  Google.QuickShare\n");
        Assert.Equal(["Microsoft.DotNet.*", "Google.QuickShare"], list);
        Assert.Contains("Microsoft.Teams", Skip);
    }

    [Fact]
    public void Rejected_list_skips_packages_with_reason()
    {
        var list = PackageSources.ParseRejectList("# Kopf\nContoso.PhotoTool   # PhotoTool: nur Zustand\r\nContoso.Burner\n");
        Assert.Equal([new RejectedEntry("Contoso.PhotoTool", "PhotoTool: nur Zustand"), new RejectedEntry("Contoso.Burner", null)], list);

        var plan = BatchPlanner.Plan(PackageSources.FromOemProject(OemProject), Catalog, [], Skip, rejectedList: list)
            .ToDictionary(i => i.Package.Name);
        Assert.Equal(BatchDecision.Rejected, plan["Contoso PhotoTool"].Decision);
        Assert.Equal("PhotoTool: nur Zustand", plan["Contoso PhotoTool"].Detail);
        Assert.Equal(BatchDecision.Rejected, plan["Contoso Burner"].Decision);
        Assert.Equal(BatchDecision.HasRule, plan["7-Zip"].Decision);        // Regel geht vor
    }

    [Fact]
    public void Ignore_list_is_the_users_decision_and_wins_over_shipped_lists()
    {
        var text = IgnoreList.AddEntry("", "Contoso.PhotoTool", "Contoso PhotoTool: keine Einstellungen");
        Assert.StartsWith("# ", text);                                        // neue Datei bekommt den Kopf
        text = IgnoreList.AddEntry(text, "Microsoft.DotNet.DesktopRuntime.10", null);
        Assert.Equal(text, IgnoreList.AddEntry(text, "contoso.phototool", "doppelt"));   // schon drin, Groß/klein egal

        var list = PackageSources.ParseRejectList(text);
        Assert.Equal([new RejectedEntry("Contoso.PhotoTool", "Contoso PhotoTool: keine Einstellungen"),
                      new RejectedEntry("Microsoft.DotNet.DesktopRuntime.10", null)], list);

        var rejected = PackageSources.ParseRejectList("Contoso.PhotoTool # mitgeliefert");
        var plan = BatchPlanner.Plan(PackageSources.FromOemProject(OemProject), Catalog, [], Skip, rejectedList: rejected, ignoredList: list)
            .ToDictionary(i => i.Package.Name);
        Assert.Equal(BatchDecision.Ignored, plan["Contoso PhotoTool"].Decision);
        Assert.Equal("Contoso PhotoTool: keine Einstellungen", plan["Contoso PhotoTool"].Detail);
        Assert.Equal(BatchDecision.Ignored, plan[".NET Desktop Runtime 10"].Decision);     // vor no-settings.list
        Assert.Equal(BatchDecision.Discover, plan["Contoso Burner"].Decision);

        var removed = IgnoreList.RemoveEntry(text, "CONTOSO.PHOTOTOOL");
        Assert.Equal([new RejectedEntry("Microsoft.DotNet.DesktopRuntime.10", null)], PackageSources.ParseRejectList(removed));
        Assert.Contains("# Dauerhaft ignorierte", removed);                   // Kommentare bleiben
        Assert.Equal(removed, IgnoreList.RemoveEntry(removed, "Contoso.PhotoTool"));
        Assert.Throws<ArgumentException>(() => IgnoreList.AddEntry(text, "a # b", null));
    }

    [Fact]
    public void Ignore_list_file_round_trip()
    {
        var dir = Directory.CreateTempSubdirectory("pk-ignore-");
        try
        {
            var path = IgnoreList.PathFor(dir.FullName);
            Assert.Empty(IgnoreList.Load(path));
            Assert.True(IgnoreList.Add(path, "AntibodySoftware.WizTree", "WizTree: eigene Entscheidung"));
            Assert.False(IgnoreList.Add(path, "AntibodySoftware.WizTree", null));
            Assert.Single(IgnoreList.Load(path));
            Assert.True(IgnoreList.Remove(path, "AntibodySoftware.WizTree"));
            Assert.False(IgnoreList.Remove(path, "AntibodySoftware.WizTree"));
            Assert.Empty(IgnoreList.Load(path));
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void Shipped_rejected_list_covers_versioned_ids_and_has_reasons()
    {
        var list = PackageSources.ParseRejectList(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "rules", "rejected.list")));
        Assert.All(list, e => Assert.False(string.IsNullOrWhiteSpace(e.Reason), e.Pattern));
        var packages = new[] { new SourcePackage("Snagit 2028", "TechSmith.Snagit.2028"), new SourcePackage("Python 3.14", "Python.Python.3.14"),
                               new SourcePackage("Visual Studio Build Tools 2026", "Microsoft.VisualStudio.BuildTools"),
                               new SourcePackage("Visual Studio Build Tools 2022", "Microsoft.VisualStudio.2022.BuildTools") };
        var plan = BatchPlanner.Plan(packages, Catalog, [], Skip, rejectedList: list);
        Assert.All(plan, i => Assert.Equal(BatchDecision.Rejected, i.Decision));
        // keine Katalogregel darf gleichzeitig als abgelehnt gelten
        Assert.DoesNotContain(Catalog.Rules, r => r.WingetId is not null && list.Any(e => new ProfileKit.Core.Paths.Glob(e.Pattern).IsMatch(r.WingetId)));
    }

    [Fact]
    public void Winget_export_and_errors()
    {
        var packages = PackageSources.FromWingetExport(Winget.WingetExport.Create([new("VideoLAN.VLC"), new("New.Tool")]));
        Assert.Equal(["VideoLAN.VLC", "New.Tool"], packages.Select(p => p.WingetId));
        Assert.Throws<InvalidDataException>(() => PackageSources.FromOemProject("""{ "apps": {} }"""));
    }

    [Fact]
    public void Describes_plan_with_header_and_one_line_per_package()
    {
        var packages = PackageSources.FromOemProject(OemProject);
        var plan = BatchPlanner.Plan(packages, Catalog, ["contosoburner"], Skip);

        var lines = BatchPlanner.Describe(plan, packages.Count).ToList();

        Assert.Equal(Text.Localizer.T("batch-plan", 8), lines[0]);
        Assert.Equal(plan.Count + 1, lines.Count);
        var photo = Assert.Single(lines, l => l.Contains("contosophototool"));
        Assert.StartsWith("  " + BatchPlanner.Label(BatchDecision.Discover), photo);
        Assert.EndsWith("Contoso.PhotoTool", photo);
        Assert.Contains(lines, l => l.Contains("Modern Winver"));                // ohne winget-ID: Programmname
        Assert.Contains(lines, l => l.Contains("(7-Zip)"));                      // Detail in Klammern
    }
}
