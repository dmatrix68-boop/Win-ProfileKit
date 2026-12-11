using ProfileKit.Core.Model;
using ProfileKit.Core.Packaging;
using ProfileKit.Windows;
using static ProfileKit.Core.Text.Localizer;

namespace ProfileKit.Cli;

/// <summary>
/// <c>profile delete | update</c> (SPEC 4.13, Profil-Editor): Module eines vorhandenen Profils (Ordner oder
/// <c>.pkprofile</c>) löschen oder vom Quellbenutzer dieses PCs neu erfassen.
/// </summary>
internal sealed partial class Commands
{
    /// <summary><c>profile delete --profile &lt;Ordner|.pkprofile&gt; --modules a,b</c>: Module entfernen (Papierkorb).</summary>
    public int ProfileDelete()
    {
        var ids = RequestedIds().ToList();
        if (ids.Count == 0) throw new CliException(T("missing-option", "--modules"));
        using var session = ProfileEditSession.Open(args.Require("profile"));
        var manifest = session.Package.ReadManifest();
        Console.WriteLine(T("profile-edit-start", manifest.Name, DescribeLocation(session)));

        // Modulordner eines Profilordners in den Papierkorb; beim entpackten Archiv liegt das alte Archiv dort
        Action<string>? discard = session.IsExtracted ? null : RecycleBin.Delete;
        var updated = ProfileEditor.RemoveModules(session.Package, ids, discard);
        foreach (var id in manifest.Modules.Select(m => m.Id).Except(updated.Modules.Select(m => m.Id), StringComparer.OrdinalIgnoreCase))
            Console.WriteLine(T("profile-module-deleted", id));
        WriteReadme(session.Package, updated);
        session.Commit(RecycleBin.Delete);
        if (session.Archive is not null) Console.WriteLine(T("archive-written", session.Archive));
        Console.WriteLine(T("profile-delete-done", manifest.Modules.Count - updated.Modules.Count, updated.Modules.Count));
        return ExitCodes.Ok;
    }

    /// <summary>
    /// <c>profile update --profile &lt;Ordner|.pkprofile&gt; [--modules a,b] [--user &lt;Name&gt;]</c>: Module neu erfassen.
    /// Ohne <c>--modules</c> alle. Quelle ist <c>--user</c> oder die Quelle laut Profil bzw. Modul – nur von diesem PC.
    /// </summary>
    public int ProfileUpdate()
    {
        using var session = ProfileEditSession.Open(args.Require("profile"));
        var package = session.Package;
        var manifest = package.ReadManifest();
        var requested = RequestedIds().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unknown = requested.Where(id => !manifest.Modules.Any(m => m.Id.Equals(id, StringComparison.OrdinalIgnoreCase))).ToList();
        if (unknown.Count > 0) throw new CliException(T("profile-module-unknown", string.Join(", ", unknown), manifest.Name));
        var modules = requested.Count == 0 ? manifest.Modules : manifest.Modules.Where(m => requested.Contains(m.Id)).ToList();

        // Quelle je Modul: --user für alle, sonst der Benutzer laut Profil/Modul – nur, wenn er von diesem PC stammt
        var userOption = args.Get("user");
        var groups = new List<(string UserName, List<ModuleEntry> Modules)>();
        foreach (var module in modules)
        {
            var userName = userOption;
            if (userName is null)
            {
                var source = manifest.SourceOf(module);
                if (!source.Machine.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase))
                    throw new CliException(T("profile-update-foreign", module.Id, source.UserName, source.Machine));
                userName = source.UserName;
            }
            var index = groups.FindIndex(g => g.UserName.Equals(userName, StringComparison.OrdinalIgnoreCase));
            if (index < 0) groups.Add((userName, [module]));
            else groups[index].Modules.Add(module);
        }

        Console.WriteLine(T("profile-edit-start", manifest.Name, DescribeLocation(session)));
        var catalog = LoadCatalog();
        var warnings = 0;
        foreach (var (userName, entries) in groups)
        {
            using var target = UserTarget.OpenUser(userName, writable: false);
            var info = new SourceInfo
            {
                Machine = Environment.MachineName,
                UserName = target.Context.UserName,
                Sid = target.Context.Sid,
                ProfilePath = target.Context.ProfilePath,
            };
            Console.WriteLine(T("profile-update-source", target.Describe(), entries.Count));
            if (!info.SameAs(manifest.Source))
                Console.WriteLine(T("profile-update-other-source", manifest.Source.UserName, manifest.Source.Machine));

            var rules = entries.Select(m =>
            {
                var rule = ProfileEditor.RuleFor(package, m.Id, catalog.Find, out var fromCatalog);
                if (!fromCatalog) Console.WriteLine(T("profile-update-stored-rule", m.Id));
                return rule;
            }).ToList();
            foreach (var result in ProfileEditor.UpdateModules(package, rules, target.Context, target.Registry, info))
            {
                Console.WriteLine(T("capture-module", result.Entry.Id, result.Entry.FileCount, FormatBytes(result.Entry.TotalBytes), result.Entry.RegistryValueCount));
                foreach (var w in result.Warnings) { Console.Error.WriteLine(T("warning", w)); warnings++; }
            }
        }

        var updated = package.ReadManifest();
        WriteReadme(package, updated);
        session.Commit();
        if (session.Archive is not null) Console.WriteLine(T("archive-written", session.Archive));
        Console.WriteLine(T("profile-update-done", modules.Count));
        if (updated.ContainsKeyfiles)
            Console.WriteLine(T("keyfile-notice", string.Join(", ", updated.Modules.Where(e => e.ContainsKeyfiles).Select(e => e.Id))));
        return warnings > 0 ? ExitCodes.Partial : ExitCodes.Ok;
    }

    private static string DescribeLocation(ProfileEditSession session) =>
        session.IsExtracted ? session.Archive!
        : session.Archive is null ? session.Package.Root
        : $"{session.Package.Root} + {Path.GetFileName(session.Archive)}";
}
