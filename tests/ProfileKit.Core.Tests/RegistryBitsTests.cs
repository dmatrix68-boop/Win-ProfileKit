using ProfileKit.Core.Catalog;
using ProfileKit.Core.Model;
using ProfileKit.Core.Packaging;
using ProfileKit.Core.Registry;

namespace ProfileKit.Core.Tests;

public class RegistryBitsTests
{
    private const string Desktop = @"HKCU\Control Panel\Desktop";

    [Fact]
    public void Binary_merge_copies_only_listed_bits()
    {
        // Byte 1: Quelle 0x60 (Bit 13 + 14 an), Ziel 0x1E (Bit 13 + 14 aus, andere an)
        var source = RegistryValue.FromBinary(Desktop, "UserPreferencesMask", [0x00, 0x60, 0xFF]);
        var target = RegistryValue.FromBinary(Desktop, "UserPreferencesMask", [0x9E, 0x1E, 0x00]);

        var merged = RegistryBits.Merge(source, target, [13, 14]);

        Assert.Equal(new byte[] { 0x9E, 0x7E, 0x00 }, merged.GetBytes());
    }

    [Fact]
    public void Binary_merge_clears_bits_that_are_off_in_source()
    {
        var source = RegistryValue.FromBinary(Desktop, "M", [0x00]);
        var target = RegistryValue.FromBinary(Desktop, "M", [0xFF]);
        Assert.Equal(new byte[] { 0xFB }, RegistryBits.Merge(source, target, [2]).GetBytes());
    }

    [Fact]
    public void Binary_merge_extends_shorter_target()
    {
        var source = RegistryValue.FromBinary(Desktop, "M", [0x00, 0x00, 0x01]);
        var target = RegistryValue.FromBinary(Desktop, "M", [0xAA]);
        Assert.Equal(new byte[] { 0xAA, 0x00, 0x01 }, RegistryBits.Merge(source, target, [16]).GetBytes());
    }

    [Fact]
    public void DWord_merge_keeps_other_bits()
    {
        var source = RegistryValue.FromDWord(Desktop, "D", 0b0101);
        var target = RegistryValue.FromDWord(Desktop, "D", unchecked((int)0xFFFF_FFF0));
        Assert.Equal(0xFFFF_FFF1L, RegistryBits.Merge(source, target, [0, 1]).Number);
    }

    [Fact]
    public void Missing_or_different_target_takes_whole_source()
    {
        var source = RegistryValue.FromBinary(Desktop, "M", [0x12, 0x34]);
        Assert.Same(source, RegistryBits.Merge(source, null, [0]));
        Assert.Same(source, RegistryBits.Merge(source, RegistryValue.FromDWord(Desktop, "M", 0), [0]));
    }

    [Fact]
    public void Apply_with_bits_leaves_other_bits_of_target()
    {
        using var root = new TempRoot();
        var alt = root.User("alt");
        var neu = root.User("neu");
        var rule = new ModuleRule
        {
            Id = "windows.test",
            DisplayName = "Test",
            Registry =
            [
                new RegistryRule { Key = Desktop, Values = ["UserPreferencesMask"], Bits = [13, 14] },
                new RegistryRule { Key = @"HKCU\Control Panel\Mouse", Values = ["MouseTrails"] },
            ],
        };

        var sourceReg = new MemoryRegistryBackend();
        sourceReg.Write(RegistryValue.FromBinary(Desktop, "UserPreferencesMask", [0x00, 0x60]));
        sourceReg.Write(RegistryValue.FromString(@"HKCU\Control Panel\Mouse", "MouseTrails", "7"));

        var package = new ProfilePackage(Path.Combine(root.Path, "p"));
        var entry = new CaptureService().CaptureModule(package, rule, alt, sourceReg).Entry;
        var source = new SourceInfo { Machine = "m", UserName = "alt", ProfilePath = alt.ProfilePath };

        var targetReg = new MemoryRegistryBackend();
        targetReg.Write(RegistryValue.FromBinary(Desktop, "UserPreferencesMask", [0x9E, 0x1E, 0x07, 0x80]));

        var report = new ApplyService().ApplyModule(package, entry.Id, source, neu, targetReg, new ApplyOptions());

        Assert.Empty(report.Warnings);
        Assert.Equal(new byte[] { 0x9E, 0x7E, 0x07, 0x80 }, targetReg.Get(Desktop, "UserPreferencesMask")!.GetBytes());
        Assert.Equal("7", targetReg.Get(@"HKCU\Control Panel\Mouse", "MouseTrails")!.Text);
    }

    [Theory]
    [InlineData("""{ "key": "HKCU\\Control Panel\\Desktop", "bits": [ 13 ] }""")]
    [InlineData("""{ "key": "HKCU\\Control Panel\\Desktop", "values": [ "A", "B" ], "bits": [ 13 ] }""")]
    [InlineData("""{ "key": "HKCU\\Control Panel\\Desktop", "values": [ "A" ], "bits": [ -1 ] }""")]
    public void Invalid_bits_rules_are_rejected(string registryEntry)
    {
        using var root = new TempRoot();
        File.WriteAllText(Path.Combine(root.Path, "x.json"),
            $$"""{ "id": "windows.x", "displayName": "X", "notes": "n", "registry": [ {{registryEntry}} ] }""");
        var catalog = RuleCatalog.Load(root.Path);
        Assert.Single(catalog.LoadErrors);
        Assert.Null(catalog.Find("windows.x"));
    }
}
