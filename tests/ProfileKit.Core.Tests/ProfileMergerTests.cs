using ProfileKit.Core.Model;
using ProfileKit.Core.Packaging;
using ProfileKit.Core.Paths;
using ProfileKit.Core.Registry;

namespace ProfileKit.Core.Tests;

public class ProfileMergerTests
{
    private static ModuleRule Rule(string id) => new()
    {
        Id = id,
        DisplayName = id,
        Files = [new FileRule { Path = $@"%APPDATA%\{id}" }],
    };

    private static void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    /// <summary>Profil eines Benutzers mit den angegebenen Modulen; Inhalt der Konfiguration: "&lt;user&gt;:&lt;pfad&gt;".</summary>
    private static ProfilePackage Capture(TempRoot root, string folder, UserContext user, params string[] modules)
    {
        var package = new ProfilePackage(Path.Combine(root.Path, folder));
        var entries = new List<ModuleEntry>();
        foreach (var id in modules)
        {
            Write(PathTokens.Expand($@"%APPDATA%\{id}\config.ini", user), $"{user.UserName}:{user.ProfilePath}");
            entries.Add(new CaptureService().CaptureModule(package, Rule(id), user, new MemoryRegistryBackend()).Entry);
        }
        package.WriteManifest(new ProfileManifest
        {
            Name = folder,
            Source = new SourceInfo { Machine = "PC-" + user.UserName, UserName = user.UserName, ProfilePath = user.ProfilePath },
            Modules = entries,
        });
        return package;
    }

    [Fact]
    public void Merge_unites_modules_and_later_profile_wins()
    {
        using var root = new TempRoot();
        var a = Capture(root, "a", root.User("anna"), "tool", "editor");
        var b = Capture(root, "b", root.User("ben"), "editor", "player");

        var target = new ProfilePackage(Path.Combine(root.Path, "merged"));
        var result = ProfileMerger.Merge([("a", a), ("b", b)], target, "Merged");

        Assert.Equal(["tool", "editor", "player"], result.Manifest.Modules.Select(m => m.Id));
        var conflict = Assert.Single(result.Conflicts);
        Assert.Equal("editor", conflict.ModuleId);
        Assert.Equal("b", conflict.KeptFrom);
        Assert.Equal(["a"], conflict.DroppedFrom);

        var manifest = target.ReadManifest();
        Assert.Equal("Merged", manifest.Name);
        Assert.Equal("anna", manifest.Source.UserName);
        Assert.Null(manifest.Modules.Single(m => m.Id == "tool").Source);              // gleiche Quelle wie das Profil
        Assert.Equal("ben", manifest.Modules.Single(m => m.Id == "editor").Source!.UserName);
        Assert.Equal("ben", manifest.SourceOf(manifest.Modules.Single(m => m.Id == "player")).UserName);
        Assert.StartsWith("ben:", File.ReadAllText(target.PackagedPathFor("editor", @"%APPDATA%\editor\config.ini")));
    }

    [Fact]
    public void Prefer_first_keeps_earlier_module()
    {
        using var root = new TempRoot();
        var a = Capture(root, "a", root.User("anna"), "editor");
        var b = Capture(root, "b", root.User("ben"), "editor");

        var target = new ProfilePackage(Path.Combine(root.Path, "merged"));
        var result = ProfileMerger.Merge([("a", a), ("b", b)], target, "Merged", preferFirst: true);

        Assert.Equal("a", Assert.Single(result.Conflicts).KeptFrom);
        Assert.Null(target.ReadManifest().Modules.Single().Source);
        Assert.StartsWith("anna:", File.ReadAllText(target.PackagedPathFor("editor", @"%APPDATA%\editor\config.ini")));
    }

    [Fact]
    public void Apply_rewrites_paths_from_the_module_source()
    {
        using var root = new TempRoot();
        var ben = root.User("ben");
        var a = Capture(root, "a", root.User("anna"), "tool");
        var b = Capture(root, "b", ben, "player");
        var target = new ProfilePackage(Path.Combine(root.Path, "merged"));
        var manifest = ProfileMerger.Merge([("a", a), ("b", b)], target, "Merged").Manifest;

        var neu = root.User("neu");
        var entry = manifest.Modules.Single(m => m.Id == "player");
        new ApplyService().ApplyModule(target, entry.Id, manifest.SourceOf(entry), neu, new MemoryRegistryBackend(), new ApplyOptions());

        Assert.Equal($"ben:{neu.ProfilePath}", File.ReadAllText(PathTokens.Expand(@"%APPDATA%\player\config.ini", neu)));
    }

    [Fact]
    public void Merge_needs_two_inputs_and_an_empty_target()
    {
        using var root = new TempRoot();
        var a = Capture(root, "a", root.User("anna"), "tool");
        var b = Capture(root, "b", root.User("ben"), "tool");
        Assert.Throws<ArgumentException>(() => ProfileMerger.Merge([("a", a)], new ProfilePackage(Path.Combine(root.Path, "m1")), "M"));
        Assert.Throws<IOException>(() => ProfileMerger.Merge([("a", a), ("b", b)], a, "M"));
    }

    [Fact]
    public void Peek_manifest_reads_archive_without_extracting()
    {
        using var root = new TempRoot();
        var a = Capture(root, "a", root.User("anna"), "tool", "editor");
        var archive = Path.Combine(root.Path, "a" + ProfilePackage.ArchiveExtension);
        a.ExportArchive(archive);

        var manifest = ProfilePackage.PeekManifest(archive);
        Assert.Equal("a", manifest.Name);
        Assert.Equal(2, manifest.Modules.Count);
        Assert.Equal("a", ProfilePackage.PeekManifest(a.Root).Name);
    }

    [Fact]
    public void Skip_parses_modules_per_input_and_patterns()
    {
        var skip = MergeSkip.Parse("editor@1, tool.*, player@2", 2);

        Assert.True(skip.IsSkipped(0, "editor"));
        Assert.False(skip.IsSkipped(1, "editor"));
        Assert.True(skip.IsSkipped(0, "tool.cli"));
        Assert.True(skip.IsSkipped(1, "tool.gui"));
        Assert.True(skip.IsSkipped(1, "player"));
        Assert.False(MergeSkip.Parse(null, 2).IsSkipped(0, "editor"));
        Assert.Equal("editor@1,player@2", MergeSkip.Format([(0, "editor"), (1, "player")]));
        Assert.Throws<FormatException>(() => MergeSkip.Parse("editor@3", 2));
        Assert.Throws<FormatException>(() => MergeSkip.Parse("editor@x", 2));
        Assert.Throws<FormatException>(() => MergeSkip.Parse("@1", 2));
    }

    [Fact]
    public void Deselected_module_does_not_count_and_other_profile_wins()
    {
        using var root = new TempRoot();
        var a = Capture(root, "a", root.User("anna"), "tool", "editor");
        var b = Capture(root, "b", root.User("ben"), "editor", "player");

        // editor in b abgewählt: a liefert es ohne Konflikt; player überall abgewählt: fehlt
        var target = new ProfilePackage(Path.Combine(root.Path, "merged"));
        var result = ProfileMerger.Merge([("a", a), ("b", b)], target, "Merged", skip: MergeSkip.Parse("editor@2,player", 2));

        Assert.Equal(["tool", "editor"], result.Manifest.Modules.Select(m => m.Id));
        Assert.Empty(result.Conflicts);
        Assert.Equal(["player"], result.Omitted);
        Assert.StartsWith("anna:", File.ReadAllText(target.PackagedPathFor("editor", @"%APPDATA%\editor\config.ini")));
        Assert.False(Directory.Exists(Path.Combine(target.Root, "modules", "player")));
    }

    [Fact]
    public void Plan_reports_winner_and_dropped_inputs()
    {
        var a = new ProfileManifest { Name = "a", Source = new SourceInfo { Machine = "pc", UserName = "u", ProfilePath = @"C:SERS" }, Modules = [Entry("tool"), Entry("editor")] };
        var b = new ProfileManifest { Name = "b", Source = new SourceInfo { Machine = "pc", UserName = "u", ProfilePath = @"C:SERS" }, Modules = [Entry("editor")] };

        var plan = ProfileMerger.Plan([a, b]);
        var editor = plan.Items.Single(i => i.ModuleId == "editor");
        Assert.Equal(1, editor.Winner);
        Assert.Equal([0], editor.Dropped);

        Assert.Equal(0, ProfileMerger.Plan([a, b], preferFirst: true).Items.Single(i => i.ModuleId == "editor").Winner);
        Assert.Empty(ProfileMerger.Plan([a, b], skip: MergeSkip.Parse("*", 2)).Items);
    }

    [Fact]
    public void Merge_without_any_selected_module_fails()
    {
        using var root = new TempRoot();
        var a = Capture(root, "a", root.User("anna"), "tool");
        var b = Capture(root, "b", root.User("ben"), "editor");

        var target = new ProfilePackage(Path.Combine(root.Path, "merged"));
        Assert.Throws<ArgumentException>(() => ProfileMerger.Merge([("a", a), ("b", b)], target, "Merged", skip: MergeSkip.Parse("*", 2)));
        Assert.False(Directory.Exists(target.Root));
    }

    private static ModuleEntry Entry(string id) => new() { Id = id, DisplayName = id };
}
