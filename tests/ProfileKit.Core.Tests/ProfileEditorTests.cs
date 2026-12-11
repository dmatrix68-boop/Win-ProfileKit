using ProfileKit.Core.Model;
using ProfileKit.Core.Packaging;
using ProfileKit.Core.Paths;
using ProfileKit.Core.Registry;

namespace ProfileKit.Core.Tests;

public class ProfileEditorTests
{
    private static ModuleRule Rule(string id) => new()
    {
        Id = id,
        DisplayName = id,
        Files = [new FileRule { Path = $@"%APPDATA%\{id}" }],
        Registry = [new RegistryRule { Key = $@"HKCU\Software\{id}" }],
    };

    private static void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static SourceInfo Info(UserContext user, string machine = "PC1") =>
        new() { Machine = machine, UserName = user.UserName, ProfilePath = user.ProfilePath };

    /// <summary>Profil mit den angegebenen Modulen; Inhalt der Konfiguration: "&lt;Text&gt;".</summary>
    private static ProfilePackage Capture(string folder, UserContext user, string text, params string[] modules)
    {
        var package = new ProfilePackage(folder);
        var entries = new List<ModuleEntry>();
        foreach (var id in modules)
        {
            Write(PathTokens.Expand($@"%APPDATA%\{id}\config.ini", user), text);
            entries.Add(new CaptureService().CaptureModule(package, Rule(id), user, new MemoryRegistryBackend(), "1.0").Entry);
        }
        package.WriteManifest(new ProfileManifest { Name = Path.GetFileName(folder), Source = Info(user), Modules = entries });
        return package;
    }

    private static string ConfigOf(ProfilePackage package, string id) =>
        File.ReadAllText(package.PackagedPathFor(id, $@"%APPDATA%\{id}\config.ini"));

    [Fact]
    public void Scan_lists_folders_and_archives_and_pairs_them_by_name()
    {
        using var root = new TempRoot();
        var lib = Path.Combine(root.Path, "lib");
        var anna = root.User("anna");
        Capture(Path.Combine(lib, "Anna"), anna, "a", "tool").ExportArchive(Path.Combine(lib, "Anna.pkprofile"));
        Capture(Path.Combine(root.Path, "tmp", "Ben"), anna, "b", "tool").ExportArchive(Path.Combine(lib, "Ben.pkprofile"));
        Capture(Path.Combine(lib, "Carl"), anna, "c", "tool");
        Directory.CreateDirectory(Path.Combine(lib, "kein-profil"));
        File.WriteAllText(Path.Combine(lib, "notiz.txt"), "x");

        var found = ProfileLibrary.Scan(lib);

        Assert.Equal(["Anna", "Ben.pkprofile", "Carl"], found.Select(l => l.Label));
        Assert.NotNull(found[0].Folder);
        Assert.EndsWith("Anna.pkprofile", found[0].Archive);
        Assert.Null(found[1].Folder);
        Assert.Equal(found[1].Archive, found[1].Primary);
        Assert.Null(found[2].Archive);
        Assert.Empty(ProfileLibrary.Scan(Path.Combine(root.Path, "fehlt")));
    }

    [Fact]
    public void RemoveModules_updates_manifest_and_discards_module_folders()
    {
        using var root = new TempRoot();
        var package = Capture(Path.Combine(root.Path, "p"), root.User("anna"), "x", "tool", "editor", "player");
        var discarded = new List<string>();
        var now = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

        var manifest = ProfileEditor.RemoveModules(package, ["EDITOR", "player"], d => { discarded.Add(d); Directory.Delete(d, true); }, now);

        Assert.Equal(["tool"], manifest.Modules.Select(m => m.Id));
        Assert.Equal(["tool"], package.ReadManifest().Modules.Select(m => m.Id));
        Assert.Equal(now, package.ReadManifest().UpdatedUtc);
        Assert.Equal(2, discarded.Count);
        Assert.False(Directory.Exists(package.ModuleDirectory("editor")));
        Assert.True(Directory.Exists(package.ModuleDirectory("tool")));
    }

    [Fact]
    public void RemoveModules_rejects_unknown_modules_and_deleting_everything()
    {
        using var root = new TempRoot();
        var package = Capture(Path.Combine(root.Path, "p"), root.User("anna"), "x", "tool", "editor");

        Assert.Throws<ArgumentException>(() => ProfileEditor.RemoveModules(package, ["fehlt"]));
        Assert.Throws<InvalidOperationException>(() => ProfileEditor.RemoveModules(package, ["tool", "editor"]));
        Assert.Equal(2, package.ReadManifest().Modules.Count);   // nichts verändert
        Assert.Null(package.ReadManifest().UpdatedUtc);
    }

    [Fact]
    public void UpdateModules_recaptures_only_selected_modules_and_keeps_order_and_version()
    {
        using var root = new TempRoot();
        var anna = root.User("anna");
        var package = Capture(Path.Combine(root.Path, "p"), anna, "alt", "tool", "editor", "player");
        Write(PathTokens.Expand(@"%APPDATA%\editor\config.ini", anna), "neu");
        Write(PathTokens.Expand(@"%APPDATA%\editor\extra.ini", anna), "neu");
        Write(PathTokens.Expand(@"%APPDATA%\tool\config.ini", anna), "neu");
        var registry = new MemoryRegistryBackend();
        registry.Write(RegistryValue.FromDWord(@"HKCU\Software\editor", "Width", 800));

        var results = ProfileEditor.UpdateModules(package, [Rule("editor")], anna, registry, Info(anna));

        var manifest = package.ReadManifest();
        Assert.Single(results);
        Assert.Equal(["tool", "editor", "player"], manifest.Modules.Select(m => m.Id));
        var editor = manifest.Modules[1];
        Assert.Equal(2, editor.FileCount);
        Assert.Equal(1, editor.RegistryValueCount);
        Assert.Equal("1.0", editor.Version);
        Assert.Null(editor.Source);                       // gleiche Quelle wie das Profil
        Assert.NotNull(manifest.UpdatedUtc);
        Assert.Equal("neu", ConfigOf(package, "editor"));
        Assert.Equal("alt", ConfigOf(package, "tool"));   // nicht ausgewählt → unverändert
        Assert.Empty(Directory.GetDirectories(package.Root, ".update-*"));
    }

    [Fact]
    public void UpdateModules_from_another_user_gives_the_module_its_own_source()
    {
        using var root = new TempRoot();
        var anna = root.User("anna");
        var ben = root.User("ben");
        var package = Capture(Path.Combine(root.Path, "p"), anna, "anna", "tool", "editor");
        Write(PathTokens.Expand(@"%APPDATA%\tool\config.ini", ben), "ben");

        ProfileEditor.UpdateModules(package, [Rule("tool")], ben, new MemoryRegistryBackend(), Info(ben));

        var manifest = package.ReadManifest();
        Assert.Equal("ben", manifest.SourceOf(manifest.Modules[0]).UserName);
        Assert.Equal(ben.ProfilePath, manifest.Modules[0].Source!.ProfilePath);
        Assert.Null(manifest.Modules[1].Source);
        Assert.Equal("ben", ConfigOf(package, "tool"));

        // zurück zur Profilquelle: eigene Quelle fällt wieder weg
        ProfileEditor.UpdateModules(package, [Rule("tool")], anna, new MemoryRegistryBackend(), Info(anna));
        Assert.Null(package.ReadManifest().Modules[0].Source);
    }

    [Fact]
    public void UpdateModules_rejects_modules_that_are_not_in_the_profile()
    {
        using var root = new TempRoot();
        var anna = root.User("anna");
        var package = Capture(Path.Combine(root.Path, "p"), anna, "x", "tool");

        Assert.Throws<ArgumentException>(() => ProfileEditor.UpdateModules(package, [Rule("fehlt")], anna, new MemoryRegistryBackend(), Info(anna)));
        Assert.Null(package.ReadManifest().UpdatedUtc);
    }

    [Fact]
    public void RuleFor_prefers_the_catalog_and_falls_back_to_the_stored_rule()
    {
        using var root = new TempRoot();
        var package = Capture(Path.Combine(root.Path, "p"), root.User("anna"), "x", "tool");
        var newer = Rule("tool") with { DisplayName = "Tool (Katalog)" };

        Assert.Same(newer, ProfileEditor.RuleFor(package, "tool", _ => newer, out var fromCatalog));
        Assert.True(fromCatalog);
        Assert.Equal("tool", ProfileEditor.RuleFor(package, "tool", _ => null, out fromCatalog).DisplayName);
        Assert.False(fromCatalog);
    }

    [Fact]
    public void EditSession_on_an_archive_rewrites_it_and_cleans_up()
    {
        using var root = new TempRoot();
        var archive = Path.Combine(root.Path, "Anna.pkprofile");
        Capture(Path.Combine(root.Path, "src"), root.User("anna"), "x", "tool", "editor").ExportArchive(archive);
        var discarded = new List<string>();

        string extracted;
        using (var session = ProfileEditSession.Open(archive))
        {
            Assert.True(session.IsExtracted);
            Assert.Equal(archive, session.Archive);
            Assert.Equal(ArchiveFormat.Zip, session.Format);
            extracted = session.Package.Root;
            ProfileEditor.RemoveModules(session.Package, ["editor"]);
            session.Commit(a => { discarded.Add(a); File.Delete(a); });
        }

        Assert.Equal([archive], discarded);
        Assert.False(Directory.Exists(extracted));
        Assert.False(File.Exists(archive + ".new"));
        Assert.Equal(["tool"], ProfilePackage.PeekManifest(archive).Modules.Select(m => m.Id));
    }

    [Fact]
    public void EditSession_on_a_folder_rewrites_its_companion_archive()
    {
        using var root = new TempRoot();
        var folder = Path.Combine(root.Path, "Anna");
        Capture(folder, root.User("anna"), "x", "tool", "editor").ExportArchive(folder + ".pkprofile");
        var alone = Path.Combine(root.Path, "Ben");
        Capture(alone, root.User("ben"), "x", "tool");

        using (var session = ProfileEditSession.Open(folder))
        {
            Assert.False(session.IsExtracted);
            Assert.Equal(folder + ".pkprofile", session.Archive);
            ProfileEditor.RemoveModules(session.Package, ["tool"]);
            session.Commit();
        }
        Assert.True(Directory.Exists(folder));
        Assert.Equal(["editor"], ProfilePackage.PeekManifest(folder + ".pkprofile").Modules.Select(m => m.Id));

        using var single = ProfileEditSession.Open(alone);
        Assert.Null(single.Archive);
        single.Commit();   // ohne Archiv: nichts zu tun
        Assert.False(File.Exists(alone + ".pkprofile"));
        Assert.Throws<FileNotFoundException>(() => ProfileEditSession.Open(Path.Combine(root.Path, "fehlt")));
    }
}
