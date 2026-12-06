using System.Text;
using ProfileKit.Core.Model;
using ProfileKit.Core.Packaging;
using ProfileKit.Core.Paths;
using ProfileKit.Core.Registry;

namespace ProfileKit.Core.Tests;

public class CaptureApplyTests
{
    private static ModuleRule Rule() => new()
    {
        Id = "tool",
        DisplayName = "Tool",
        WingetId = "Vendor.Tool",
        Files =
        [
            new FileRule { Path = @"%APPDATA%\Tool" },
            new FileRule { Path = @"%PROGRAMFILES%\Tool\license.key", Kind = FileKind.Keyfile },
            new FileRule { Path = @"%LOCALAPPDATA%\Fehlt" },
        ],
        Registry = [new RegistryRule { Key = @"HKCU\Software\Tool" }],
        Excludes = ["*.log", @"cache\**"],
    };

    private static void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    [Fact]
    public void Capture_then_apply_to_other_user_rewrites_paths()
    {
        using var root = new TempRoot();
        var alt = root.User("alt");
        var neu = root.User("neu");

        Write(PathTokens.Expand(@"%APPDATA%\Tool\config.ini", alt), $"last={alt.ProfilePath}{Path.DirectorySeparatorChar}Documents");
        Write(PathTokens.Expand(@"%APPDATA%\Tool\sub\data.json", alt), "{}");
        Write(PathTokens.Expand(@"%APPDATA%\Tool\run.log", alt), "log");
        Write(PathTokens.Expand(@"%APPDATA%\Tool\cache\big.bin", alt), "cache");
        Write(PathTokens.Expand(@"%PROGRAMFILES%\Tool\license.key", alt), "KEY-123");

        var sourceReg = new MemoryRegistryBackend();
        sourceReg.Write(RegistryValue.FromString(@"HKCU\Software\Tool", "LastDir", alt.ProfilePath + @"\Downloads"));
        sourceReg.Write(RegistryValue.FromDWord(@"HKCU\Software\Tool\Window", "Width", 800));
        sourceReg.Write(RegistryValue.FromString(@"HKCU\Software\Other", "X", "nicht erfassen"));

        var package = new ProfilePackage(Path.Combine(root.Path, "profile"));
        var capture = new CaptureService().CaptureModule(package, Rule(), alt, sourceReg, "1.2.3");

        Assert.Equal(3, capture.Entry.FileCount);       // config.ini, sub/data.json, license.key
        Assert.Equal(2, capture.Entry.RegistryValueCount);
        Assert.True(capture.Entry.ContainsKeyfiles);
        Assert.Empty(capture.Warnings);                 // fehlender optionaler Pfad ist kein Fehler
        Assert.False(File.Exists(package.PackagedPathFor("tool", @"%APPDATA%\Tool\run.log")));
        Assert.False(File.Exists(package.PackagedPathFor("tool", @"%APPDATA%\Tool\cache\big.bin")));

        var source = new SourceInfo { Machine = "VM1", UserName = "alt", ProfilePath = alt.ProfilePath };
        package.WriteManifest(new ProfileManifest { Name = "Test", Source = source, Modules = [capture.Entry] });

        // vorhandene Datei beim Ziel → muss gesichert werden
        Write(PathTokens.Expand(@"%APPDATA%\Tool\config.ini", neu), "alt-inhalt-von-neu");
        var targetReg = new MemoryRegistryBackend();
        targetReg.Write(RegistryValue.FromDWord(@"HKCU\Software\Tool\Window", "Width", 1024));

        var backup = Path.Combine(root.Path, "backup");
        var report = new ApplyService().ApplyModule(package, "tool", source, neu, targetReg, new ApplyOptions { BackupDirectory = backup });

        Assert.Empty(report.Warnings);
        // license.key liegt maschinenweit (%PROGRAMFILES%) und ist beim Ziel schon identisch vorhanden → übersprungen
        Assert.Equal(2, report.FilesWritten);
        Assert.Contains(report.Actions, a => a.Kind == ApplyActionKind.Skip && a.Target.EndsWith("license.key") && a.Detail == "unverändert");
        Assert.Equal(2, report.ValuesWritten);

        var config = File.ReadAllText(PathTokens.Expand(@"%APPDATA%\Tool\config.ini", neu));
        Assert.Equal($"last={neu.ProfilePath}{Path.DirectorySeparatorChar}Documents", config);
        Assert.True(File.Exists(PathTokens.Expand(@"%APPDATA%\Tool\sub\data.json", neu)));
        Assert.Equal(neu.ProfilePath + @"\Downloads", targetReg.Get(@"HKCU\Software\Tool", "LastDir")!.Text);
        Assert.Equal(800, targetReg.Get(@"HKCU\Software\Tool\Window", "Width")!.Number);
        Assert.Null(targetReg.Get(@"HKCU\Software\Other", "X"));

        var backedUp = Directory.GetFiles(backup, "config.ini", SearchOption.AllDirectories).Single();
        Assert.Equal("alt-inhalt-von-neu", File.ReadAllText(backedUp));
        var regBackup = Json.Read<List<ApplyService.RegistryBackupEntry>>(Path.Combine(backup, "tool", "registry-before.json"));
        Assert.Contains(regBackup, e => e.Name == "Width" && e.Previous!.Number == 1024);
        Assert.Contains(regBackup, e => e.Name == "LastDir" && e.Previous is null);
    }

    [Fact]
    public void Dry_run_changes_nothing()
    {
        using var root = new TempRoot();
        var alt = root.User("alt");
        var neu = root.User("neu");
        Write(PathTokens.Expand(@"%APPDATA%\Tool\config.ini", alt), "x");
        var reg = new MemoryRegistryBackend();
        reg.Write(RegistryValue.FromDWord(@"HKCU\Software\Tool", "A", 1));

        var package = new ProfilePackage(Path.Combine(root.Path, "p"));
        var entry = new CaptureService().CaptureModule(package, Rule(), alt, reg).Entry;
        var source = new SourceInfo { Machine = "m", UserName = "alt", ProfilePath = alt.ProfilePath };

        var targetReg = new MemoryRegistryBackend();
        var report = new ApplyService().ApplyModule(package, entry.Id, source, neu, targetReg, new ApplyOptions { DryRun = true });

        Assert.Equal(1, report.FilesWritten);
        Assert.Equal(1, report.ValuesWritten);
        Assert.False(Directory.Exists(neu.ProfilePath));
        Assert.Empty(targetReg.All);
    }

    [Fact]
    public void Unchanged_files_are_skipped_on_second_apply()
    {
        using var root = new TempRoot();
        var alt = root.User("alt");
        var neu = root.User("neu");
        Write(PathTokens.Expand(@"%APPDATA%\Tool\config.ini", alt), $"last={alt.ProfilePath}");
        var package = new ProfilePackage(Path.Combine(root.Path, "p"));
        var entry = new CaptureService().CaptureModule(package, Rule(), alt, new MemoryRegistryBackend()).Entry;
        var source = new SourceInfo { Machine = "m", UserName = "alt", ProfilePath = alt.ProfilePath };

        var first = new ApplyService().ApplyModule(package, entry.Id, source, neu, new MemoryRegistryBackend(), new ApplyOptions());
        Assert.Equal(1, first.FilesWritten);

        // Inhalt beim Ziel ist bereits umgeschrieben → identisch → wird nicht erneut geschrieben
        var second = new ApplyService().ApplyModule(package, entry.Id, source, neu, new MemoryRegistryBackend(), new ApplyOptions());
        Assert.Equal(0, second.FilesWritten);
        Assert.Contains(second.Actions, a => a.Kind == ApplyActionKind.Skip && a.Detail == "unverändert");

        Write(PathTokens.Expand(@"%APPDATA%\Tool\config.ini", neu), "geändert");
        var third = new ApplyService().ApplyModule(package, entry.Id, source, neu, new MemoryRegistryBackend(), new ApplyOptions());
        Assert.Equal(1, third.FilesWritten);
        Assert.Equal($"last={neu.ProfilePath}", File.ReadAllText(PathTokens.Expand(@"%APPDATA%\Tool\config.ini", neu)));
    }

    [Fact]
    public void Machine_scope_can_be_skipped()
    {
        using var root = new TempRoot();
        var alt = root.User("alt");
        Write(PathTokens.Expand(@"%PROGRAMFILES%\Tool\license.key", alt), "KEY");
        var package = new ProfilePackage(Path.Combine(root.Path, "p"));
        var entry = new CaptureService().CaptureModule(package, Rule(), alt, new MemoryRegistryBackend()).Entry;
        var source = new SourceInfo { Machine = "m", UserName = "alt", ProfilePath = alt.ProfilePath };

        var report = new ApplyService().ApplyModule(package, entry.Id, source, root.User("neu"), new MemoryRegistryBackend(),
            new ApplyOptions { IncludeMachineScope = false });
        Assert.Equal(0, report.FilesWritten);
        Assert.Contains(report.Actions, a => a.Kind == ApplyActionKind.Skip);
    }

    [Fact]
    public void Archive_round_trip()
    {
        using var root = new TempRoot();
        var alt = root.User("alt");
        Write(PathTokens.Expand(@"%APPDATA%\Tool\ü.ini", alt), "inhalt");
        var package = new ProfilePackage(Path.Combine(root.Path, "Profil"));
        var entry = new CaptureService().CaptureModule(package, Rule(), alt, new MemoryRegistryBackend()).Entry;
        package.WriteManifest(new ProfileManifest
        {
            Name = "Profil",
            Source = new SourceInfo { Machine = "m", UserName = "alt", ProfilePath = alt.ProfilePath },
            Modules = [entry],
        });

        var archive = Path.Combine(root.Path, "Profil" + ProfilePackage.ArchiveExtension);
        package.ExportArchive(archive);
        var opened = ProfilePackage.Open(archive);
        Assert.Equal("Profil", opened.ReadManifest().Name);
        Assert.Equal("inhalt", File.ReadAllText(opened.PackagedPathFor("tool", @"%APPDATA%\Tool\ü.ini")));
        Assert.Equal("Vendor.Tool", opened.ReadModule("tool").WingetId);
        Assert.Equal(ArchiveFormat.Zip, SevenZip.Detect(archive));
    }

    /// <summary>Wie <see cref="Archive_round_trip"/>, aber als 7z – läuft nur, wenn 7-Zip vorhanden ist (CI: windows-latest).</summary>
    [Fact]
    public void Archive_round_trip_7z()
    {
        if (!SevenZip.IsAvailable) return;
        using var root = new TempRoot();
        var alt = root.User("alt");
        Write(PathTokens.Expand(@"%APPDATA%\Tool\ü.ini", alt), "inhalt");
        // eine zweite profile.json tiefer im Baum darf PeekManifest nicht verwirren
        Write(PathTokens.Expand(@"%APPDATA%\Tool\profile.json", alt), "{}");
        var package = new ProfilePackage(Path.Combine(root.Path, "Profil"));
        var entry = new CaptureService().CaptureModule(package, Rule(), alt, new MemoryRegistryBackend()).Entry;
        package.WriteManifest(new ProfileManifest
        {
            Name = "Profil 7z",
            Source = new SourceInfo { Machine = "m", UserName = "alt", ProfilePath = alt.ProfilePath },
            Modules = [entry],
        });

        var archive = Path.Combine(root.Path, "Profil" + ProfilePackage.ArchiveExtension);
        package.ExportArchive(archive, ArchiveFormat.SevenZip);
        Assert.Equal(ArchiveFormat.SevenZip, SevenZip.Detect(archive));
        Assert.Equal("Profil 7z", ProfilePackage.PeekManifest(archive).Name);
        Assert.Contains("profile.json", SevenZip.List(archive));

        var opened = ProfilePackage.Open(archive);
        Assert.Equal("Profil 7z", opened.ReadManifest().Name);
        Assert.Equal("inhalt", File.ReadAllText(opened.PackagedPathFor("tool", @"%APPDATA%\Tool\ü.ini")));
        Assert.Equal("Vendor.Tool", opened.ReadModule("tool").WingetId);

        // erneutes Packen ersetzt das Archiv, statt es zu ergänzen
        package.ExportArchive(archive, ArchiveFormat.SevenZip);
        Assert.Equal(SevenZip.List(archive).Count, SevenZip.List(archive).Distinct().Count());
    }

    [Fact]
    public void Detect_treats_short_and_zip_files_as_zip()
    {
        using var root = new TempRoot();
        var tiny = Path.Combine(root.Path, "tiny.pkprofile");
        File.WriteAllBytes(tiny, [0x37, 0x7A]);
        Assert.Equal(ArchiveFormat.Zip, SevenZip.Detect(tiny));
        var fake7z = Path.Combine(root.Path, "fake.pkprofile");
        File.WriteAllBytes(fake7z, [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0, 4]);
        Assert.Equal(ArchiveFormat.SevenZip, SevenZip.Detect(fake7z));
    }

    [Theory]
    [InlineData("../evil")]
    [InlineData("Großbuchstaben")]
    [InlineData("")]
    public void Invalid_module_ids_are_rejected(string id) =>
        Assert.Throws<ArgumentException>(() => ProfilePackage.ValidateId(id));
}
