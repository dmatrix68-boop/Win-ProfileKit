using ProfileKit.Core.Catalog;
using ProfileKit.Core.Model;
using ProfileKit.Core.Planning;
using ProfileKit.Core.Text;
using ProfileKit.Core.Winget;

namespace ProfileKit.Core.Tests;

public class CatalogTests
{
    private static readonly string RulesDir = Path.Combine(AppContext.BaseDirectory, "rules");

    /// <summary>Programme ohne winget-Paket: werden nur über den Namen in „Apps &amp; Features“ erkannt.</summary>
    private static readonly string[] WithoutWingetPackage = ["rightclicktools"];

    [Fact]
    public void Shipped_catalog_is_valid()
    {
        var catalog = RuleCatalog.Load(RulesDir);
        Assert.Empty(catalog.LoadErrors);
        Assert.True(catalog.Rules.Count >= 8);
        foreach (var rule in catalog.Rules)
        {
            Assert.False(string.IsNullOrWhiteSpace(rule.Notes), $"{rule.Id}: notes fehlt");
            Assert.True(rule.IsWindowsModule || rule.WingetId is not null || WithoutWingetPackage.Contains(rule.Id), $"{rule.Id}: winget-ID fehlt");
            Assert.True(rule.Files.Count + rule.Registry.Count > 0, $"{rule.Id}: leer");
        }
    }

    [Fact]
    public void WinRar_keyfiles_are_marked()
    {
        var winrar = RuleCatalog.Load(RulesDir).FindByWingetId("rarlab.winrar");
        Assert.NotNull(winrar);
        Assert.True(winrar!.ContainsKeyfiles);
    }

    [Theory]
    [InlineData("totalcommander", @"wcx_ftp.ini")]   // FTP-Zugangsdaten
    [InlineData("powertoys", @"PowerToys Run\Logs\0.1\log.txt")]
    [InlineData("everything", "Everything-1.5a.db")]
    [InlineData("xnviewmp", "Thumb.db")]
    public void Sensitive_or_cache_files_are_excluded(string id, string relative)
    {
        var rule = RuleCatalog.Load(RulesDir).Find(id)!;
        Assert.True(new Paths.ExcludeSet(rule.Excludes).IsExcluded(relative), $"{id}: {relative} sollte ausgeschlossen sein");
    }

    [Fact]
    public void RustDesk_never_captures_id_and_password_file()
    {
        var rule = RuleCatalog.Load(RulesDir).Find("rustdesk")!;
        Assert.DoesNotContain(rule.Files, f => f.Path.EndsWith(@"\RustDesk.toml", StringComparison.OrdinalIgnoreCase)
                                             || f.Path.EndsWith(@"\config", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void OpenWhispr_captures_no_secrets_or_history()
    {
        var rule = RuleCatalog.Load(RulesDir).Find("openwhispr.openwhispr")!;
        string[] forbidden = [".env", "secure-keys", "auth-token.bin", "transcriptions.db", "connectors", ".openwhispr"];
        Assert.DoesNotContain(rule.Files, f => forbidden.Any(x => f.Path.EndsWith(x, StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain(rule.Files, f => f.Path.EndsWith(@"\open-whispr", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void RStudio_captures_no_license_or_run_state()
    {
        var rule = RuleCatalog.Load(RulesDir).Find("r-tools.r-studio")!;
        var root = Assert.Single(rule.Registry, r => r.Key.EndsWith(@"\00000000", StringComparison.Ordinal));
        Assert.NotEmpty(root.Values);   // leer hieße: alle Werte, auch L2 und RunGuard*
        Assert.DoesNotContain(root.Values, v => v == "L2" || v.StartsWith("RunGuard", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ProcessLasso_removes_config_password_hash()
    {
        var rule = RuleCatalog.Load(RulesDir).Find("bitsum.processlasso")!;
        Assert.Contains(rule.Redact, r => r.File == "prolasso.ini" && r.Ini.Contains("Administration.ConfigPasswordMD5"));
        Assert.DoesNotContain(rule.Registry, r => r.Key.StartsWith("HKLM", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Later_directories_override_earlier()
    {
        using var root = new TempRoot();
        var own = Path.Combine(root.Path, "own");
        Directory.CreateDirectory(own);
        File.WriteAllText(Path.Combine(own, "x.json"), """{ "id": "7zip", "displayName": "Eigene", "wingetId": "7zip.7zip", "notes": "n" }""");
        File.WriteAllText(Path.Combine(own, "kaputt.json"), """{ "id": "kaputt", "displayName": "K", "files": [ { "path": "C:\\absolut" } ] }""");

        var catalog = RuleCatalog.Load(RulesDir, own);
        Assert.Equal("Eigene", catalog.Find("7zip")!.DisplayName);
        Assert.Equal(Path.Combine(own, "x.json"), catalog.FileOf("7zip"));          // Datei der geltenden Regel
        Assert.StartsWith(RulesDir, RuleCatalog.Load(RulesDir).FileOf("7zip"));
        Assert.Null(catalog.FileOf("kaputt"));
        Assert.Single(catalog.LoadErrors);
        Assert.Null(catalog.Find("kaputt"));
    }

    [Fact]
    public void Planner_distinguishes_installed_missing_and_windows()
    {
        var modules = new List<ModuleEntry>
        {
            new() { Id = "windows.mouse", DisplayName = "Maus" },
            new() { Id = "7zip", DisplayName = "7-Zip", WingetId = "7zip.7zip" },
            new() { Id = "winrar", DisplayName = "WinRAR", WingetId = "RARLab.WinRAR" },
        };
        var plan = ApplyPlanner.Plan(modules, [new InstalledPackage("7ZIP.7ZIP")], installMissing: true);

        Assert.Equal(["7zip", "winrar", "windows.mouse"], plan.Select(p => p.Module.Id));
        Assert.Equal(PlanAction.ConfigureOnly, plan[0].Action);
        Assert.Equal(PlanAction.InstallAndConfigure, plan[1].Action);
        Assert.Equal(PlanAction.ConfigureOnly, plan[2].Action);

        var noInstall = ApplyPlanner.Plan(modules, [], installMissing: false);
        Assert.Equal(PlanAction.ConfigureWithoutProgram, noInstall.Single(p => p.Module.Id == "winrar").Action);
    }

    [Fact]
    public void Localizer_has_same_keys_in_both_languages() =>
        Assert.Equal(Localizer.German.Keys.Order(), Localizer.English.Keys.Order());
}
