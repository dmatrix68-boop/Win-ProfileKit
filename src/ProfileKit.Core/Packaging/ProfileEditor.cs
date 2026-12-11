using ProfileKit.Core.Model;
using ProfileKit.Core.Paths;
using ProfileKit.Core.Registry;
using ProfileKit.Core.Text;

namespace ProfileKit.Core.Packaging;

/// <summary>
/// Ablage eines gespeicherten Profils: Ordner, <c>.pkprofile</c> oder beides – ein Ordner und ein gleichnamiges Archiv
/// daneben (Ausgabe „Ordner + .pkprofile“) gelten als ein Profil.
/// </summary>
public sealed record ProfileLocation(string? Folder, string? Archive)
{
    /// <summary>Was gelesen und bearbeitet wird: der Ordner, falls vorhanden, sonst das Archiv.</summary>
    public string Primary => Folder ?? Archive ?? throw new InvalidOperationException("Leere Profilablage.");

    /// <summary>Kurzname für Listen: Ordnername bzw. Dateiname des Archivs.</summary>
    public string Label => Folder is not null
        ? Path.GetFileName(Path.TrimEndingDirectorySeparator(Folder))
        : Path.GetFileName(Archive!);
}

/// <summary>Findet die gespeicherten Profile in einem Ordner (Profil-Editor, SPEC 4.13).</summary>
public static class ProfileLibrary
{
    /// <summary>
    /// Unterordner mit <c>profile.json</c> und <c>.pkprofile</c>-Dateien direkt im Ordner, nach Namen sortiert. Ein
    /// Ordner und das gleichnamige Archiv daneben ergeben einen Eintrag.
    /// </summary>
    public static IReadOnlyList<ProfileLocation> Scan(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System };
        var byName = new SortedDictionary<string, ProfileLocation>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var dir in Directory.EnumerateDirectories(folder, "*", options))
        {
            if (File.Exists(Path.Combine(dir, ProfilePackage.ManifestFileName)))
                byName[Path.GetFileName(dir)] = new ProfileLocation(Path.GetFullPath(dir), CompanionArchive(dir));
        }
        foreach (var file in Directory.EnumerateFiles(folder, "*" + ProfilePackage.ArchiveExtension, options))
        {
            // EnumerateFiles findet mit "*.pkprofile" auch längere Endungen (8.3-Namen) – nur die echte Endung zählt
            if (!file.EndsWith(ProfilePackage.ArchiveExtension, StringComparison.OrdinalIgnoreCase)) continue;
            var name = Path.GetFileNameWithoutExtension(file);
            if (!byName.ContainsKey(name)) byName[name] = new ProfileLocation(null, Path.GetFullPath(file));
        }
        return byName.Values.ToList();
    }

    /// <summary>Gleichnamiges <c>.pkprofile</c> neben einem Profilordner, sonst null.</summary>
    public static string? CompanionArchive(string folder)
    {
        var archive = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + ProfilePackage.ArchiveExtension;
        return File.Exists(archive) ? archive : null;
    }
}

/// <summary>
/// Ein Profil zum Bearbeiten öffnen: Ordner direkt, ein <c>.pkprofile</c> entpackt in einen temporären Ordner. Nach dem
/// Bearbeiten schreibt <see cref="Commit"/> das Archiv im bisherigen Format (ZIP/7z) neu – auch das Begleitarchiv eines
/// Ordners, damit beide gleich bleiben.
/// </summary>
public sealed class ProfileEditSession : IDisposable
{
    private ProfileEditSession(ProfilePackage package, string? archive, bool extracted)
    {
        Package = package;
        Archive = archive;
        IsExtracted = extracted;
        Format = archive is not null ? SevenZip.Detect(archive) : ArchiveFormat.Zip;
    }

    public ProfilePackage Package { get; }

    /// <summary>true = <see cref="Package"/> ist ein entpacktes Archiv in einem temporären Ordner.</summary>
    public bool IsExtracted { get; }

    /// <summary>Archiv, das nach dem Bearbeiten neu geschrieben wird; null bei einem Ordner ohne Begleitarchiv.</summary>
    public string? Archive { get; }

    /// <summary>Format, in dem <see cref="Archive"/> vorlag und wieder geschrieben wird.</summary>
    public ArchiveFormat Format { get; }

    public static ProfileEditSession Open(string pathOrArchive)
    {
        var full = Path.GetFullPath(pathOrArchive);
        if (ProfilePackage.IsArchive(full))
            return new ProfileEditSession(ProfilePackage.Open(full), full, extracted: true);
        var package = new ProfilePackage(full);
        if (!package.Exists) throw new FileNotFoundException(Localizer.T("profile-not-found", full));
        return new ProfileEditSession(package, ProfileLibrary.CompanionArchive(full), extracted: false);
    }

    /// <summary>
    /// Schreibt <see cref="Archive"/> neu: erst neben das alte, dann wird das alte über <paramref name="discardOldArchive"/>
    /// beseitigt (z. B. Papierkorb; null = löschen) und das neue umbenannt.
    /// </summary>
    public void Commit(Action<string>? discardOldArchive = null)
    {
        if (Archive is null) return;
        var fresh = Archive + ".new";
        Package.ExportArchive(fresh, Format);
        try
        {
            if (File.Exists(Archive)) (discardOldArchive ?? File.Delete)(Archive);
            File.Move(fresh, Archive);
        }
        catch
        {
            if (File.Exists(fresh) && File.Exists(Archive)) File.Delete(fresh);
            throw;
        }
    }

    public void Dispose()
    {
        if (!IsExtracted) return;
        try { FileSystem.DeleteDirectory(Package.Root); }
        catch (IOException) { /* Reste in %TEMP% sind unkritisch */ }
    }
}

/// <summary>Module eines vorhandenen Profils löschen oder neu erfassen (Profil-Editor, SPEC 4.13).</summary>
public static class ProfileEditor
{
    /// <summary>
    /// Entfernt Module aus dem Profil. Erst wird das Manifest geschrieben, dann werden die Modulordner über
    /// <paramref name="discardDirectory"/> beseitigt (z. B. Papierkorb; null = löschen) – bricht das ab, verweist das Profil
    /// trotzdem nur auf vorhandene Module.
    /// </summary>
    /// <exception cref="ArgumentException">Unbekanntes Modul.</exception>
    /// <exception cref="InvalidOperationException">Es würden alle Module gelöscht.</exception>
    public static ProfileManifest RemoveModules(ProfilePackage package, IReadOnlyCollection<string> moduleIds,
        Action<string>? discardDirectory = null, DateTimeOffset? now = null)
    {
        var manifest = package.ReadManifest();
        var ids = new HashSet<string>(moduleIds, StringComparer.OrdinalIgnoreCase);
        RequireKnown(manifest, ids);
        var remaining = manifest.Modules.Where(m => !ids.Contains(m.Id)).ToList();
        if (remaining.Count == 0) throw new InvalidOperationException(Localizer.T("profile-delete-all", manifest.Name));

        var updated = manifest with { Modules = remaining, UpdatedUtc = now ?? DateTimeOffset.UtcNow };
        package.WriteManifest(updated);
        foreach (var removed in manifest.Modules.Where(m => ids.Contains(m.Id)))
        {
            var dir = package.ModuleDirectory(removed.Id);
            if (Directory.Exists(dir)) (discardDirectory ?? (d => FileSystem.DeleteDirectory(d)))(dir);
        }
        return updated;
    }

    /// <summary>
    /// Erfasst Module des Profils neu vom Benutzer <paramref name="source"/>. Erst wird alles in einen Zwischenordner
    /// erfasst, dann werden die alten Module ersetzt; Reihenfolge, Version und übrige Module bleiben. Weicht
    /// <paramref name="sourceInfo"/> von der Quelle des Profils ab, bekommen die Module ihre eigene <c>source</c>.
    /// </summary>
    /// <param name="rules">Regeln der zu erfassenden Module (Katalog oder <c>module.json</c> aus dem Profil).</param>
    /// <exception cref="ArgumentException">Modul gehört nicht zum Profil.</exception>
    public static IReadOnlyList<CaptureResult> UpdateModules(ProfilePackage package, IReadOnlyList<ModuleRule> rules,
        UserContext source, IRegistryBackend registry, SourceInfo sourceInfo, CaptureService? service = null, DateTimeOffset? now = null)
    {
        var manifest = package.ReadManifest();
        RequireKnown(manifest, rules.Select(r => r.Id));
        if (rules.Count == 0) return [];
        service ??= new CaptureService();

        var staging = new ProfilePackage(Path.Combine(package.Root, ".update-" + Guid.NewGuid().ToString("N")[..8]));
        try
        {
            var results = rules.Select(rule => service.CaptureModule(staging, rule, source, registry)).ToList();

            var modules = manifest.Modules.ToList();
            var ownSource = sourceInfo.SameAs(manifest.Source) ? null : sourceInfo;
            foreach (var result in results)
            {
                var id = result.Entry.Id;
                var target = package.ModuleDirectory(id);
                FileSystem.DeleteDirectory(target);
                Directory.Move(staging.ModuleDirectory(id), target);
                var index = modules.FindIndex(m => m.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                modules[index] = result.Entry with { Version = modules[index].Version, Source = ownSource };
            }
            package.WriteManifest(manifest with { Modules = modules, UpdatedUtc = now ?? DateTimeOffset.UtcNow });
            return results;
        }
        finally
        {
            try { FileSystem.DeleteDirectory(staging.Root); }
            catch (IOException) { /* leerer Rest im Profilordner ist unkritisch */ }
        }
    }

    /// <summary>Regel für ein Modul beim Update: die geltende Katalogregel, sonst die im Profil gespeicherte.</summary>
    public static ModuleRule RuleFor(ProfilePackage package, string moduleId, Func<string, ModuleRule?> catalog, out bool fromCatalog)
    {
        var rule = catalog(moduleId);
        fromCatalog = rule is not null;
        return rule ?? package.ReadModule(moduleId);
    }

    private static void RequireKnown(ProfileManifest manifest, IEnumerable<string> ids)
    {
        var unknown = ids.Where(id => !manifest.Modules.Any(m => m.Id.Equals(id, StringComparison.OrdinalIgnoreCase))).ToList();
        if (unknown.Count > 0) throw new ArgumentException(Localizer.T("profile-module-unknown", string.Join(", ", unknown), manifest.Name));
    }
}
