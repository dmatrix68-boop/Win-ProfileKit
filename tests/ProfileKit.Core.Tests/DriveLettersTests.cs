using ProfileKit.Core.Paths;

namespace ProfileKit.Core.Tests;

public class DriveLettersTests
{
    [Fact]
    public void Skips_letters_in_use_and_starts_at_D()
    {
        var free = DriveLetters.Free(['C', 'D', 'E', 'g', 'H'], []);
        Assert.Equal('F', free[0]);
        Assert.DoesNotContain('D', free);
        Assert.DoesNotContain('G', free);
        Assert.DoesNotContain('A', free);
        Assert.DoesNotContain('C', free);
        Assert.Equal('Z', free[^1]);
    }

    [Fact]
    public void Reserved_letters_come_last()
    {
        // D gehört z. B. zu einem gerade abgezogenen Thunderbolt-Datenträger
        var free = DriveLetters.Free(['C'], ['D', 'F']);
        Assert.Equal('E', free[0]);
        Assert.Equal(['D', 'F'], free.TakeLast(2));
    }

    [Fact]
    public void Empty_when_everything_is_in_use()
    {
        Assert.Empty(DriveLetters.Free(DriveLetters.Candidates, []));
    }

    [Theory]
    [InlineData("D:", 'D')]
    [InlineData(@"d:\", 'D')]
    [InlineData(@"\DosDevices\Z:", 'Z')]
    [InlineData("H", 'H')]
    [InlineData("Global", null)]
    [InlineData(@"\??\Volume{1234}", null)]
    [InlineData("", null)]
    public void Parses_drive_names(string name, char? expected)
    {
        Assert.Equal(expected, DriveLetters.Parse(name));
    }
}
