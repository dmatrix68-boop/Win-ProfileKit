using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.Json;
using ProfileKit.Core.Backup;
using static ProfileKit.Core.Text.Localizer;

namespace ProfileKit.Windows;

/// <summary>Backup-Job in der Aufgabenplanung samt Laufzeitdaten.</summary>
/// <param name="Job">null, wenn die Aufgabe keinen lesbaren Job enthält (von Hand angelegt oder beschädigt).</param>
/// <param name="ProgramPath">Pfad von <c>profilekit.exe</c> laut Aufgabe.</param>
/// <param name="LastResult">Ergebnis laut Aufgabenplanung (bei conhost immer 0 – maßgeblich ist <see cref="BackupStatus"/>).</param>
public sealed record BackupTaskEntry(string TaskName, BackupJob? Job, string? ProgramPath, DateTime? LastRun, DateTime? NextRun,
    int? LastResult, string State);

/// <summary>
/// Backup-Jobs als Aufgaben im Ordner <see cref="BackupJob.TaskFolder"/> der Aufgabenplanung anlegen, auflisten und
/// löschen. Läuft über das PowerShell-Modul ScheduledTasks (in Windows enthalten, keine Adminrechte nötig für eigene Aufgaben).
/// </summary>
[SupportedOSPlatform("windows")]
public static class BackupTasks
{
    /// <summary>Benutzer, unter dem neue Aufgaben laufen (SID des angemeldeten Benutzers).</summary>
    public static string CurrentUserId => WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserDomainName + "\\" + Environment.UserName;

    /// <summary>Legt die Aufgabe an oder ersetzt eine gleichnamige.</summary>
    public static void Register(BackupJob job, string cliPath, string language)
    {
        var xml = BackupTaskXml.Build(job, cliPath, CurrentUserId, language);
        var file = Path.Combine(Path.GetTempPath(), "Win-ProfileKit", "task-" + Guid.NewGuid().ToString("N")[..8] + ".xml");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, xml, System.Text.Encoding.Unicode);
        try
        {
            Run($"""
                Register-ScheduledTask -TaskPath {Quote(BackupJob.TaskFolder)} -TaskName {Quote(job.Name)} -Xml (Get-Content -LiteralPath {Quote(file)} -Raw) -Force | Out-Null
                """);
        }
        finally
        {
            try { File.Delete(file); } catch (IOException) { }
        }
    }

    /// <summary>Löscht die Aufgabe; false, wenn es sie nicht gibt.</summary>
    public static bool Delete(string name)
    {
        var output = Run($"""
            $t = Get-ScheduledTask -TaskPath {Quote(BackupJob.TaskFolder)} -TaskName {Quote(name)} -ErrorAction SilentlyContinue
            if ($t) {"{"} Unregister-ScheduledTask -InputObject $t -Confirm:$false; 'DELETED' {"}"}
            """);
        return output.Contains("DELETED", StringComparison.Ordinal);
    }

    /// <summary>Alle Aufgaben im Backup-Ordner (die der Benutzer sehen darf), nach Namen sortiert.</summary>
    public static IReadOnlyList<BackupTaskEntry> List()
    {
        var json = Run($$"""
            $items = @(Get-ScheduledTask -TaskPath {{Quote(BackupJob.TaskFolder)}} -ErrorAction SilentlyContinue | ForEach-Object {
                $info = $_ | Get-ScheduledTaskInfo -ErrorAction SilentlyContinue
                [pscustomobject]@{
                    Name = $_.TaskName
                    State = [string]$_.State
                    Xml = (Export-ScheduledTask -TaskName $_.TaskName -TaskPath $_.TaskPath)
                    LastRun = if ($info -and $info.LastRunTime -and $info.LastRunTime.Year -gt 2000) { $info.LastRunTime.ToString('o') } else { $null }
                    NextRun = if ($info -and $info.NextRunTime) { $info.NextRunTime.ToString('o') } else { $null }
                    LastResult = if ($info) { [int]$info.LastTaskResult } else { $null }
                }
            })
            ConvertTo-Json -InputObject $items -Depth 3 -Compress
            """).Trim();
        if (json.Length == 0) return [];

        var result = new List<BackupTaskEntry>();
        using var doc = JsonDocument.Parse(json);
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            var xml = Str(e, "Xml") ?? string.Empty;
            result.Add(new BackupTaskEntry(
                Str(e, "Name") ?? "?",
                BackupTaskXml.Parse(xml),
                BackupTaskXml.ProgramPath(xml),
                Date(Str(e, "LastRun")),
                Date(Str(e, "NextRun")),
                e.TryGetProperty("LastResult", out var r) && r.ValueKind == JsonValueKind.Number ? r.GetInt32() : null,
                Str(e, "State") ?? string.Empty));
        }
        return result.OrderBy(t => t.TaskName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Gibt es schon eine Aufgabe dieses Namens?</summary>
    public static bool Exists(string name) =>
        Run($"if (Get-ScheduledTask -TaskPath {Quote(BackupJob.TaskFolder)} -TaskName {Quote(name)} -ErrorAction SilentlyContinue) {{ 'YES' }}")
            .Contains("YES", StringComparison.Ordinal);

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static DateTime? Date(string? text) =>
        text is not null && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d.ToLocalTime() : null;

    private static string Quote(string text) => "'" + text.Replace("'", "''") + "'";

    /// <summary>Führt ein PowerShell-Skript aus; Fehler → <see cref="InvalidOperationException"/> mit der Meldung von PowerShell.</summary>
    private static string Run(string script)
    {
        var full = "$ErrorActionPreference = 'Stop'\n$ProgressPreference = 'SilentlyContinue'\n"
                   + "[Console]::OutputEncoding = [Text.Encoding]::UTF8\n" + script
                   // Ohne exit 0 endet powershell.exe mit 1, sobald ein stumm geschalteter Fehler $? auf false gesetzt hat
                   // (z. B. Get-ScheduledTask ohne Treffer). Echte Fehler brechen wegen 'Stop' vorher mit 1 ab.
                   + "\nexit 0\n";
        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
        };
        var encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(full));
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", encoded }) psi.ArgumentList.Add(a);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("powershell.exe");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(1)))
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw new TimeoutException("ScheduledTasks");
        }
        if (process.ExitCode != 0) throw new InvalidOperationException(T("backup-task-failed", CleanError(stderr.Result)));
        return stdout.Result;
    }

    /// <summary>Nur die eigentliche Meldung aus einem PowerShell-Fehler (ohne CLIXML und Positionsangaben).</summary>
    private static string CleanError(string error)
    {
        var lines = error.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => !l.StartsWith("#< CLIXML", StringComparison.Ordinal) && !l.StartsWith("At line", StringComparison.OrdinalIgnoreCase)
                        && !l.StartsWith("In Zeile", StringComparison.OrdinalIgnoreCase) && !l.StartsWith('+'))
            .ToList();
        return lines.Count > 0 ? string.Join(" ", lines) : error.Trim();
    }
}
