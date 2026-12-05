using System.Diagnostics;
using ProfileKit.Core.Text;

namespace ProfileKit.App.Services;

/// <summary>
/// Öffnet Regeldateien im eingestellten Editor (<see cref="UiSettings.Editor"/>). Ohne Einstellung Notepad++,
/// wenn es installiert ist, sonst der Windows-Editor.
/// </summary>
public static class ExternalEditor
{
    /// <summary>Notepad++ an den üblichen Orten (Installer x64/x86, Benutzerinstallation, Scoop) oder im PATH.</summary>
    public static string? FindNotepadPlusPlus()
    {
        string Env(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        var candidates = new List<string>
        {
            Path.Combine(Env(Environment.SpecialFolder.ProgramFiles), "Notepad++", "notepad++.exe"),
            Path.Combine(Env(Environment.SpecialFolder.ProgramFilesX86), "Notepad++", "notepad++.exe"),
            Path.Combine(Env(Environment.SpecialFolder.LocalApplicationData), "Programs", "Notepad++", "notepad++.exe"),
            Path.Combine(Env(Environment.SpecialFolder.UserProfile), "scoop", "apps", "notepadplusplus", "current", "notepad++.exe"),
        };
        candidates.AddRange((Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(dir => Path.Combine(dir, "notepad++.exe")));
        return candidates.FirstOrDefault(p => { try { return File.Exists(p); } catch (ArgumentException) { return false; } });
    }

    /// <summary>Editor, der verwendet wird: Einstellung (Umgebungsvariablen erlaubt), sonst Notepad++, sonst Notepad.</summary>
    public static string Resolve(string? configured) =>
        !string.IsNullOrWhiteSpace(configured)
            ? Environment.ExpandEnvironmentVariables(configured.Trim().Trim('"'))
            : FindNotepadPlusPlus() ?? "notepad.exe";

    /// <summary>Öffnet die Dateien; der Windows-Editor kann nur eine Datei je Fenster.</summary>
    public static void Open(IReadOnlyList<string> files)
    {
        if (files.Count == 0) return;
        var editor = Resolve(UiSettings.Load().Editor);
        if (Path.IsPathRooted(editor) && !File.Exists(editor))
            throw new FileNotFoundException(Localizer.T("ui-editor-missing", editor), editor);

        var oneEach = Path.GetFileName(editor).Equals("notepad.exe", StringComparison.OrdinalIgnoreCase);
        var batches = oneEach ? files.Select(f => new[] { f }).ToList() : new List<string[]> { files.ToArray() };
        foreach (var batch in batches)
        {
            var start = new ProcessStartInfo(editor) { UseShellExecute = false };
            foreach (var f in batch) start.ArgumentList.Add(f);
            Process.Start(start)?.Dispose();
        }
    }
}
