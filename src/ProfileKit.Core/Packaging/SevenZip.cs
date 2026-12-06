using System.Diagnostics;
using System.Text;
using ProfileKit.Core.Text;

namespace ProfileKit.Core.Packaging;

/// <summary>Format eines <c>.pkprofile</c>: ZIP (Standard, ohne Zusatzprogramm) oder 7z (7-Zip, LZMA2, maximale Kompression).</summary>
public enum ArchiveFormat { Zip, SevenZip }

/// <summary>
/// Anbindung an 7-Zip über dessen Kommandozeilenprogramm (<c>7z.exe</c> mit <c>7z.dll</c>). Gesucht wird zuerst die
/// mitgelieferte Kopie (<c>7-Zip\</c> neben <c>profilekit.exe</c>, in den Release-Paketen), dann eine installierte
/// 7-Zip-Version und der Suchpfad. So kann „Anwenden“ 7z-Profile auch auf Rechnern ohne 7-Zip lesen.
/// </summary>
public static class SevenZip
{
    /// <summary>Ordnername der mitgelieferten Kopie im Paket.</summary>
    public const string BundledFolder = "7-Zip";

    private static readonly byte[] Signature = [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C];

    /// <summary>Pfad von 7z.exe; null, wenn 7-Zip nicht gefunden wurde.</summary>
    public static string? ExecutablePath => Candidates().FirstOrDefault(File.Exists);

    public static bool IsAvailable => ExecutablePath is not null;

    /// <summary>Suchreihenfolge: mitgeliefert (neben dem Programm bzw. eine Ebene darüber für <c>app\</c>), installiert, PATH.</summary>
    public static IEnumerable<string> Candidates()
    {
        var baseDir = AppContext.BaseDirectory;
        yield return Path.Combine(baseDir, BundledFolder, "7z.exe");
        if (Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(baseDir)) is { } parent)
            yield return Path.Combine(parent, BundledFolder, "7z.exe");
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            var dir = Environment.GetFolderPath(folder);
            if (dir.Length > 0) yield return Path.Combine(dir, "7-Zip", "7z.exe");
        }
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in new[] { "7z.exe", "7z", "7zz" })
            {
                string candidate;
                try { candidate = Path.Combine(dir.Trim('"'), name); }
                catch (ArgumentException) { continue; }
                yield return candidate;
            }
        }
    }

    /// <summary>Erkennt das Format an den ersten Bytes (7z-Signatur, sonst ZIP).</summary>
    public static ArchiveFormat Detect(string archive)
    {
        var head = new byte[Signature.Length];
        using (var stream = File.OpenRead(archive))
        {
            if (stream.Read(head, 0, head.Length) < head.Length) return ArchiveFormat.Zip;
        }
        return head.AsSpan().SequenceEqual(Signature) ? ArchiveFormat.SevenZip : ArchiveFormat.Zip;
    }

    /// <summary>Packt den Inhalt von <paramref name="sourceDirectory"/> als 7z mit maximaler Kompression (LZMA2, <c>-mx9</c>).</summary>
    public static void Pack(string sourceDirectory, string archive)
    {
        var full = Path.GetFullPath(archive);
        if (File.Exists(full)) File.Delete(full);
        Run(["a", "-t7z", "-mx9", "-m0=lzma2", "-ms=on", "-mmt=on", "-y", full, "*"], sourceDirectory);
    }

    /// <summary>
    /// Entpackt ein 7z-Archiv nach <paramref name="targetDirectory"/>. Vorher werden die Einträge geprüft: keine absoluten
    /// Pfade und kein <c>..</c> – wie beim ZIP-Import.
    /// </summary>
    public static void Extract(string archive, string targetDirectory)
    {
        foreach (var entry in List(archive))
        {
            var normalized = entry.Replace('/', '\\');
            if (Path.IsPathRooted(normalized) || normalized.Split('\\').Any(p => p == ".."))
                throw new InvalidDataException(Localizer.T("archive-bad-entry", entry));
        }
        Directory.CreateDirectory(targetDirectory);
        Run(["x", "-y", "-o" + Path.GetFullPath(targetDirectory), Path.GetFullPath(archive)], null);
    }

    /// <summary>Einträge (relative Pfade) eines 7z-Archivs.</summary>
    public static IReadOnlyList<string> List(string archive)
    {
        var output = Encoding.UTF8.GetString(Run(["l", "-slt", Path.GetFullPath(archive)], null));
        var entries = new List<string>();
        var inEntries = false;
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("----------", StringComparison.Ordinal)) { inEntries = true; continue; }
            if (inEntries && line.StartsWith("Path = ", StringComparison.Ordinal)) entries.Add(line[7..]);
        }
        return entries;
    }

    /// <summary>Liest eine einzelne Datei aus dem Archiv, ohne den Rest zu entpacken (z. B. <c>profile.json</c>).</summary>
    public static byte[] ReadEntry(string archive, string entry) =>
        Run(["e", "-so", Path.GetFullPath(archive), entry], null);

    /// <summary>Startet 7z.exe; liefert die Standardausgabe als Bytes. Exitcode ≥ 2 (Fehler) → <see cref="IOException"/>.</summary>
    private static byte[] Run(IReadOnlyList<string> args, string? workingDirectory)
    {
        var exe = ExecutablePath ?? throw new InvalidOperationException(Localizer.T("sevenzip-missing"));
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = workingDirectory ?? Environment.CurrentDirectory,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        // ohne Fortschrittsanzeige, Ausgaben in UTF-8; beim Packen/Entpacken auch ohne Meldungen auf stdout
        psi.ArgumentList.Add("-bsp0");
        psi.ArgumentList.Add("-sccUTF-8");
        if (args[0] is "a" or "x") psi.ArgumentList.Add("-bso0");

        using var process = Process.Start(psi) ?? throw new InvalidOperationException(exe);
        var stderr = process.StandardError.ReadToEndAsync();
        using var buffer = new MemoryStream();
        process.StandardOutput.BaseStream.CopyTo(buffer);
        process.WaitForExit();
        // 0 = OK, 1 = Warnung (z. B. gesperrte Datei übersprungen), ab 2 Fehler
        if (process.ExitCode >= 2)
            throw new IOException(Localizer.T("sevenzip-failed", process.ExitCode, stderr.Result.Trim()));
        return buffer.ToArray();
    }
}
