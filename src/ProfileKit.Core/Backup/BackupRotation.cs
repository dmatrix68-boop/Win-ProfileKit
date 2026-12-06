using System.Globalization;
using ProfileKit.Core.Packaging;

namespace ProfileKit.Core.Backup;

/// <summary>Eine vorhandene Sicherung im Zielordner.</summary>
/// <param name="Path">Ordner oder <c>.pkprofile</c>-Datei.</param>
/// <param name="Created">Zeitpunkt aus dem Namen (Ortszeit).</param>
public sealed record BackupVersion(string Path, DateTime Created, bool IsArchive);

/// <summary>
/// Versionen eines Backup-Jobs: <c>&lt;Job&gt;_JJJJ-MM-TT_HHMMSS</c> als Ordner oder <c>.pkprofile</c>. Beim Aufräumen
/// bleiben die neuesten n erhalten (First in, first out); andere Dateien im Zielordner werden nie angefasst.
/// </summary>
public static class BackupRotation
{
    private const string StampFormat = "yyyy-MM-dd_HHmmss";

    /// <summary>Name der neuen Version (ohne Endung).</summary>
    public static string VersionName(string job, DateTime created) =>
        job + "_" + created.ToString(StampFormat, CultureInfo.InvariantCulture);

    /// <summary>Zeitstempel aus einem Eintragsnamen, wenn er zu <paramref name="job"/> gehört; sonst null.</summary>
    public static DateTime? ParseVersion(string job, string entryName)
    {
        var name = entryName.EndsWith(ProfilePackage.ArchiveExtension, StringComparison.OrdinalIgnoreCase)
            ? entryName[..^ProfilePackage.ArchiveExtension.Length]
            : entryName;
        var prefix = job + "_";
        if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || name.Length != prefix.Length + StampFormat.Length) return null;
        return DateTime.TryParseExact(name[prefix.Length..], StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var created)
            ? created : null;
    }

    /// <summary>Alle Versionen eines Jobs im Zielordner, älteste zuerst.</summary>
    public static IReadOnlyList<BackupVersion> Find(string target, string job)
    {
        if (!Directory.Exists(target)) return [];
        var versions = new List<BackupVersion>();
        foreach (var dir in Directory.EnumerateDirectories(target))
            if (ParseVersion(job, System.IO.Path.GetFileName(dir)) is { } created) versions.Add(new BackupVersion(dir, created, false));
        foreach (var file in Directory.EnumerateFiles(target, "*" + ProfilePackage.ArchiveExtension))
            if (ParseVersion(job, System.IO.Path.GetFileName(file)) is { } created) versions.Add(new BackupVersion(file, created, true));
        return versions.OrderBy(v => v.Created).ThenBy(v => v.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Versionen, die beim Behalten der neuesten <paramref name="keep"/> wegfallen (älteste zuerst).</summary>
    public static IReadOnlyList<BackupVersion> Surplus(IReadOnlyList<BackupVersion> versions, int keep) =>
        versions.OrderBy(v => v.Created).Take(Math.Max(0, versions.Count - Math.Max(1, keep))).ToList();

    /// <summary>Löscht eine Version endgültig.</summary>
    public static void Delete(BackupVersion version)
    {
        if (version.IsArchive) File.Delete(version.Path);
        else FileSystem.DeleteDirectory(version.Path);
    }
}

/// <summary>Ergebnis des letzten Laufs, für die Liste der Backup-Jobs (die Aufgabenplanung sieht den Exitcode nicht).</summary>
public sealed record BackupStatus
{
    public DateTime LastRunUtc { get; init; }
    public int ExitCode { get; init; }
    public string? Version { get; init; }
    public string? Message { get; init; }

    /// <summary>Ordner für Status und Protokoll: <c>%LOCALAPPDATA%\Win-ProfileKit\backup-jobs</c>.</summary>
    public static string Folder => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win-ProfileKit", "backup-jobs");

    public static string StatusPath(string job) => System.IO.Path.Combine(Folder, job + ".json");

    public static string LogPath(string job) => System.IO.Path.Combine(Folder, job + ".log");

    public static BackupStatus? Load(string job)
    {
        try { return File.Exists(StatusPath(job)) ? Json.Read<BackupStatus>(StatusPath(job)) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException) { return null; }
    }

    public void Save(string job) => Json.Write(StatusPath(job), this);
}
