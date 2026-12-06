using System.Text;
using ProfileKit.Core.Backup;
using ProfileKit.Core.Packaging;
using ProfileKit.Core.Planning;
using ProfileKit.Core.Text;
using ProfileKit.Windows;
using static ProfileKit.Core.Text.Localizer;

namespace ProfileKit.Cli;

/// <summary>
/// <c>backup create | list | delete | run</c> (SPEC 4.12): Backup-Jobs in der Aufgabenplanung. <c>run</c> ist der Aufruf,
/// den die Aufgabe ausführt: die Module des angemeldeten Benutzers als neue Version erfassen, danach die ältesten
/// Versionen über der gewünschten Anzahl löschen.
/// </summary>
internal sealed partial class Commands
{
    private BackupJob JobFromArgs() => BackupJob.FromOptions(args.Get, args.Has);

    private static void ThrowIfInvalid(BackupJob job)
    {
        var errors = job.Validate();
        if (errors.Count > 0) throw new CliException(string.Join(" ", errors));
    }

    /// <summary><c>backup create</c>: Aufgabe anlegen; mit <c>--force</c> ersetzen, mit <c>--replace &lt;alt&gt;</c> umbenennen.</summary>
    public int BackupCreate()
    {
        var job = JobFromArgs();
        ThrowIfInvalid(job);
        if (job.Format == BackupFormat.SevenZip && !ProfileKit.Core.Packaging.SevenZip.IsAvailable) throw new CliException(T("sevenzip-missing"));
        var replace = args.Get("replace");
        var renaming = replace is not null && !replace.Equals(job.Name, StringComparison.OrdinalIgnoreCase);
        if (!args.Has("force") && (replace is null || renaming) && BackupTasks.Exists(job.Name))
            throw new CliException(T("backup-exists", job.Name));

        var cli = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "profilekit.exe");
        BackupTasks.Register(job, cli, Localizer.Language);
        if (renaming)
        {
            if (BackupTasks.Delete(replace!)) Console.WriteLine(T("backup-deleted", replace!));
            // Protokoll und letzter Status gehören zum Job, nicht zum Namen
            foreach (var (from, to) in new[] { (BackupStatus.LogPath(replace!), BackupStatus.LogPath(job.Name)), (BackupStatus.StatusPath(replace!), BackupStatus.StatusPath(job.Name)) })
            {
                try { if (File.Exists(from)) File.Move(from, to, overwrite: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Console.Error.WriteLine(T("warning", ex.Message)); }
            }
        }
        Console.WriteLine(T("backup-created", job.Name, job.Schedule.Describe(), job.Target, job.Keep, job.Modules.Count));
        return ExitCodes.Ok;
    }

    /// <summary><c>backup list</c>: alle Backup-Jobs der Aufgabenplanung.</summary>
    public int BackupList()
    {
        var tasks = BackupTasks.List();
        if (tasks.Count == 0) { Console.WriteLine(T("backup-none")); return ExitCodes.Ok; }
        foreach (var t in tasks)
        {
            Console.WriteLine(t.TaskName + (t.Job?.Enabled == false ? "  " + T("backup-disabled") : string.Empty));
            if (t.Job is not { } job) { Console.WriteLine("  " + T("backup-unreadable")); continue; }
            Console.WriteLine("  " + T("backup-list-when", job.Schedule.Describe(), t.NextRun?.ToString("g") ?? "-"));
            Console.WriteLine("  " + T("backup-list-target", job.Target, job.Keep, BackupJob.FormatText(job.Format)));
            Console.WriteLine("  " + T("backup-list-modules", job.Modules.Count, string.Join(", ", job.Modules)));
            if (BackupStatus.Load(t.TaskName) is { } status)
                Console.WriteLine("  " + T("backup-list-last", status.LastRunUtc.ToLocalTime().ToString("g"), status.ExitCode, status.Message ?? string.Empty));
            if (t.ProgramPath is { } program && !File.Exists(program))
                Console.Error.WriteLine("  " + T("warning", T("backup-program-missing", program)));
        }
        return ExitCodes.Ok;
    }

    /// <summary><c>backup delete --name &lt;Job&gt;</c>: Aufgabe entfernen (vorhandene Sicherungen bleiben).</summary>
    public int BackupDelete()
    {
        var name = args.Require("name");
        if (!BackupTasks.Delete(name)) { Console.Error.WriteLine(T("backup-not-found", name)); return ExitCodes.Error; }
        Console.WriteLine(T("backup-deleted", name));
        return ExitCodes.Ok;
    }

    /// <summary><c>backup run</c>: eine Version erfassen und alte Versionen aufräumen. Ausgabe auch ins Protokoll des Jobs.</summary>
    public int BackupRun()
    {
        var job = JobFromArgs();
        ThrowIfInvalid(job);
        using var log = BackupLogWriter.Open(job.Name);
        var started = DateTime.Now;
        var version = BackupRotation.VersionName(job.Name, started);
        var outDir = Path.Combine(job.Target, version);
        var archive = outDir + ProfilePackage.ArchiveExtension;
        Console.WriteLine(T("backup-run-start", job.Name, started.ToString("g"), job.Target));

        int code;
        string? message = null;
        try
        {
            var catalog = LoadCatalog();
            var filter = new ModuleFilter(string.Join(',', job.Modules));
            var rules = catalog.Rules.Where(r => filter.Matches(r.Id)).OrderBy(r => r.Id, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var id in job.Modules.Where(id => !id.Contains('*') && catalog.Find(id) is null))
                Console.Error.WriteLine(T("warning", T("module-unknown", id)));
            if (rules.Count == 0) throw new InvalidOperationException(T("no-modules"));

            Directory.CreateDirectory(job.Target);
            using (var source = UserTarget.OpenCurrent())
            {
                code = CaptureRules(source, outDir, job.Name, rules, new Dictionary<string, string?>(), inventory: null);
            }

            // Erst nach einer gelungenen Sicherung aufräumen – ein Fehlschlag soll keine alten Versionen kosten
            var surplus = BackupRotation.Surplus(BackupRotation.Find(job.Target, job.Name), job.Keep);
            foreach (var old in surplus)
            {
                try
                {
                    BackupRotation.Delete(old);
                    Console.WriteLine(T("backup-removed", Path.GetFileName(old.Path)));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine(T("warning", ex.Message));
                    code = ExitCodes.Partial;
                }
            }
            message = T(code == ExitCodes.Ok ? "backup-run-ok" : "backup-run-partial", job.Format == BackupFormat.Folder ? version : Path.GetFileName(archive));
            Console.WriteLine(message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException
                                       or System.Security.SecurityException or System.ComponentModel.Win32Exception or InvalidDataException)
        {
            code = ExitCodes.Error;
            message = ex.Message;
            Console.Error.WriteLine(T("error", ex.Message));
            // Halbe Version entfernen, damit sie beim Aufräumen nicht als gültige Sicherung zählt
            try
            {
                if (Directory.Exists(outDir)) FileSystem.DeleteDirectory(outDir);
                if (File.Exists(archive)) File.Delete(archive);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }

        new BackupStatus { LastRunUtc = started.ToUniversalTime(), ExitCode = code, Version = version, Message = message }.Save(job.Name);
        Console.WriteLine(T("backup-run-end", code));
        return code;
    }
}

/// <summary>
/// Schreibt die Konsolenausgabe während <c>backup run</c> zusätzlich in <c>%LOCALAPPDATA%\Win-ProfileKit\backup-jobs\&lt;Job&gt;.log</c>.
/// Die Aufgabe läuft ohne Fenster; das Protokoll ist die einzige Spur. Es wird auf etwa 1 MB begrenzt.
/// </summary>
internal sealed class BackupLogWriter : IDisposable
{
    private const long MaxBytes = 1_000_000;
    private readonly TextWriter _out = Console.Out;
    private readonly TextWriter _error = Console.Error;
    private readonly StreamWriter? _file;

    private BackupLogWriter(string job)
    {
        var path = BackupStatus.LogPath(job);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Trim(path);
            _file = new StreamWriter(path, append: true, new UTF8Encoding(false)) { AutoFlush = true };
            _file.WriteLine();
            Console.SetOut(new Tee(_out, _file, null));
            Console.SetError(new Tee(_error, _file, "! "));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _error.WriteLine(T("warning", ex.Message));   // ohne Protokoll weiter
        }
    }

    public static BackupLogWriter Open(string job) => new(job);

    /// <summary>Hält das Protokoll klein: über 1 MB bleibt die zweite Hälfte (ab einer Zeilengrenze) erhalten.</summary>
    private static void Trim(string path)
    {
        if (!File.Exists(path) || new FileInfo(path).Length <= MaxBytes) return;
        var text = File.ReadAllText(path);
        var cut = text.IndexOf('\n', text.Length / 2);
        File.WriteAllText(path, cut < 0 ? string.Empty : text[(cut + 1)..], new UTF8Encoding(false));
    }

    public void Dispose()
    {
        Console.SetOut(_out);
        Console.SetError(_error);
        _file?.Dispose();
    }

    private sealed class Tee(TextWriter console, TextWriter file, string? prefix) : TextWriter
    {
        private bool _lineStart = true;

        public override Encoding Encoding => console.Encoding;

        public override void Write(char value)
        {
            console.Write(value);
            if (_lineStart && value != '\n')
            {
                file.Write(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss "));
                if (prefix is not null) file.Write(prefix);
            }
            if (value != '\r') file.Write(value);
            _lineStart = value == '\n';
        }

        public override void Flush()
        {
            console.Flush();
            file.Flush();
        }
    }
}
