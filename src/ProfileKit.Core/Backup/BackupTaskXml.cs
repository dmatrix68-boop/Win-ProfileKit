using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using ProfileKit.Core.Packaging;

namespace ProfileKit.Core.Backup;

/// <summary>
/// Aufgabendefinition (Task Scheduler XML, Schema 1.2) für einen Backup-Job – und der Weg zurück. Der Job selbst steht
/// als JSON im Element <c>Data</c>; Zeitplan, Rechte und „verpasste Läufe nachholen“ werden beim Lesen aus den echten
/// Einstellungen der Aufgabe übernommen, damit Änderungen in der Aufgabenplanung sichtbar bleiben.
/// </summary>
public static class BackupTaskXml
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    /// <summary>
    /// Aufgabe für <paramref name="job"/>. Sie läuft als <paramref name="userId"/> (SID oder DOMÄNE\Name), nur solange der
    /// Benutzer angemeldet ist – dafür ist kein Kennwort nötig. <c>conhost --headless</c> verhindert ein Konsolenfenster.
    /// </summary>
    public static string Build(BackupJob job, string cliPath, string userId, string language)
    {
        var s = job.Schedule;
        var run = new List<string> { "--headless", cliPath };
        run.AddRange(job.RunArgs());
        run.AddRange(["--lang", language]);

        var task = new XElement(Ns + "Task", new XAttribute("version", "1.2"),
            new XElement(Ns + "RegistrationInfo",
                new XElement(Ns + "Author", "Win-ProfileKit"),
                new XElement(Ns + "Description", Text.Localizer.T("backup-task-description", job.Name, job.Target, job.Keep)),
                new XElement(Ns + "URI", BackupJob.TaskFolder + job.Name)),
            new XElement(Ns + "Triggers", Trigger(s, userId)),
            new XElement(Ns + "Principals",
                new XElement(Ns + "Principal", new XAttribute("id", "Author"),
                    new XElement(Ns + "UserId", userId),
                    new XElement(Ns + "LogonType", "InteractiveToken"),
                    new XElement(Ns + "RunLevel", job.Highest ? "HighestAvailable" : "LeastPrivilege"))),
            new XElement(Ns + "Settings",
                new XElement(Ns + "MultipleInstancesPolicy", "IgnoreNew"),
                new XElement(Ns + "DisallowStartIfOnBatteries", "false"),
                new XElement(Ns + "StopIfGoingOnBatteries", "false"),
                new XElement(Ns + "StartWhenAvailable", job.CatchUp ? "true" : "false"),
                new XElement(Ns + "RunOnlyIfNetworkAvailable", "false"),
                new XElement(Ns + "Enabled", job.Enabled ? "true" : "false"),
                new XElement(Ns + "ExecutionTimeLimit", "PT4H"),
                new XElement(Ns + "Priority", "7")),
            new XElement(Ns + "Data", JsonSerializer.Serialize(job, Json.Options)),
            new XElement(Ns + "Actions", new XAttribute("Context", "Author"),
                new XElement(Ns + "Exec",
                    new XElement(Ns + "Command", "conhost.exe"),
                    new XElement(Ns + "Arguments", CommandLine.Join(run)),
                    new XElement(Ns + "WorkingDirectory", Path.GetDirectoryName(cliPath) ?? string.Empty))));
        return new XDocument(new XDeclaration("1.0", "UTF-16", null), task).ToString();
    }

    private static XElement Trigger(BackupSchedule s, string userId)
    {
        if (s.Frequency == BackupFrequency.Logon)
        {
            return new XElement(Ns + "LogonTrigger",
                new XElement(Ns + "Enabled", "true"),
                new XElement(Ns + "UserId", userId),
                new XElement(Ns + "Delay", "PT2M"));
        }

        XElement schedule = s.Frequency switch
        {
            BackupFrequency.Weekly => new XElement(Ns + "ScheduleByWeek",
                new XElement(Ns + "WeeksInterval", s.Interval),
                new XElement(Ns + "DaysOfWeek", BackupSchedule.OrderedDays(s.Days).Select(d => new XElement(Ns + d.ToString())))),
            BackupFrequency.Monthly => new XElement(Ns + "ScheduleByMonth",
                new XElement(Ns + "DaysOfMonth", new XElement(Ns + "Day", s.DayOfMonth)),
                new XElement(Ns + "Months", CultureInfo.InvariantCulture.DateTimeFormat.MonthNames.Where(m => m.Length > 0).Select(m => new XElement(Ns + m)))),
            _ => new XElement(Ns + "ScheduleByDay", new XElement(Ns + "DaysInterval", s.Interval)),
        };
        return new XElement(Ns + "CalendarTrigger",
            new XElement(Ns + "StartBoundary", s.Start.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)),
            new XElement(Ns + "Enabled", "true"),
            schedule);
    }

    /// <summary>
    /// Job aus einer exportierten Aufgabe; null, wenn sie keinen lesbaren Job enthält (z. B. von Hand angelegt).
    /// </summary>
    public static BackupJob? Parse(string xml)
    {
        XDocument doc;
        try { doc = XDocument.Parse(xml); }
        catch (System.Xml.XmlException) { return null; }
        var root = doc.Root;
        if (root is null) return null;
        var ns = root.Name.Namespace;

        BackupJob? job;
        try { job = root.Element(ns + "Data")?.Value is { Length: > 0 } data ? JsonSerializer.Deserialize<BackupJob>(data, Json.Options) : null; }
        catch (JsonException) { return null; }
        if (job is null) return null;

        var settings = root.Element(ns + "Settings");
        var runLevel = root.Element(ns + "Principals")?.Element(ns + "Principal")?.Element(ns + "RunLevel")?.Value;
        job = job with
        {
            Highest = runLevel is not null ? runLevel == "HighestAvailable" : job.Highest,
            CatchUp = settings?.Element(ns + "StartWhenAvailable")?.Value is { } catchUp ? catchUp == "true" : job.CatchUp,
            Enabled = settings?.Element(ns + "Enabled")?.Value != "false",
        };
        var triggers = root.Element(ns + "Triggers")?.Elements().ToList() ?? [];
        return triggers.Count == 1 && ParseTrigger(triggers[0], ns, job.Schedule) is { } schedule ? job with { Schedule = schedule } : job;
    }

    /// <summary>Programmpfad der CLI aus der Aktion (erstes Argument nach <c>--headless</c>), sonst der Befehl selbst.</summary>
    public static string? ProgramPath(string xml)
    {
        try
        {
            var root = XDocument.Parse(xml).Root;
            if (root is null) return null;
            var exec = root.Element(root.Name.Namespace + "Actions")?.Element(root.Name.Namespace + "Exec");
            var command = exec?.Element(root.Name.Namespace + "Command")?.Value;
            var args = CommandLine.Split(exec?.Element(root.Name.Namespace + "Arguments")?.Value ?? string.Empty);
            return command is not null && command.EndsWith("conhost.exe", StringComparison.OrdinalIgnoreCase) && args.Count >= 2 && args[0] == "--headless"
                ? args[1] : command;
        }
        catch (System.Xml.XmlException) { return null; }
    }

    private static BackupSchedule? ParseTrigger(XElement trigger, XNamespace ns, BackupSchedule fallback)
    {
        if (trigger.Name == ns + "LogonTrigger") return fallback with { Frequency = BackupFrequency.Logon };
        if (trigger.Name != ns + "CalendarTrigger") return null;
        if (trigger.Element(ns + "StartBoundary")?.Value is not { } startText
            || !DateTime.TryParse(startText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var start)) return null;
        if (start.Kind != DateTimeKind.Unspecified) start = DateTime.SpecifyKind(start.ToLocalTime(), DateTimeKind.Unspecified);

        if (trigger.Element(ns + "ScheduleByDay") is { } byDay)
            return fallback with { Frequency = BackupFrequency.Daily, Start = start, Interval = Int(byDay.Element(ns + "DaysInterval"), 1) };
        if (trigger.Element(ns + "ScheduleByWeek") is { } byWeek)
        {
            var days = byWeek.Element(ns + "DaysOfWeek")?.Elements()
                .Select(e => Enum.TryParse<DayOfWeek>(e.Name.LocalName, out var d) ? d : (DayOfWeek?)null)
                .OfType<DayOfWeek>().ToList() ?? [];
            return fallback with { Frequency = BackupFrequency.Weekly, Start = start, Interval = Int(byWeek.Element(ns + "WeeksInterval"), 1), Days = BackupSchedule.OrderedDays(days).ToList() };
        }
        if (trigger.Element(ns + "ScheduleByMonth") is { } byMonth)
        {
            var days = byMonth.Element(ns + "DaysOfMonth")?.Elements(ns + "Day").ToList() ?? [];
            return days.Count == 1 ? fallback with { Frequency = BackupFrequency.Monthly, Start = start, DayOfMonth = Int(days[0], 1) } : null;
        }
        return null;
    }

    private static int Int(XElement? e, int fallback) =>
        int.TryParse(e?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;
}

/// <summary>Windows-Kommandozeilen bauen und zerlegen (Regeln von <c>CommandLineToArgvW</c>).</summary>
public static class CommandLine
{
    public static string Join(IEnumerable<string> args) => string.Join(' ', args.Select(Quote));

    public static string Quote(string arg)
    {
        if (arg.Length > 0 && arg.IndexOfAny([' ', '\t', '"']) < 0) return arg;
        var sb = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var c in arg)
        {
            if (c == '\\') { backslashes++; continue; }
            if (c == '"') sb.Append('\\', backslashes * 2 + 1).Append('"');
            else sb.Append('\\', backslashes).Append(c);
            backslashes = 0;
        }
        return sb.Append('\\', backslashes * 2).Append('"').ToString();
    }

    public static IReadOnlyList<string> Split(string commandLine)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        var hasArg = false;
        for (var i = 0; i < commandLine.Length; i++)
        {
            var c = commandLine[i];
            if (c == '\\')
            {
                var start = i;
                while (i < commandLine.Length && commandLine[i] == '\\') i++;
                var count = i - start;
                if (i < commandLine.Length && commandLine[i] == '"')
                {
                    current.Append('\\', count / 2);
                    if (count % 2 == 1) current.Append('"');
                    else { inQuotes = !inQuotes; }
                }
                else
                {
                    current.Append('\\', count);
                    i--;
                }
                hasArg = true;
                continue;
            }
            if (c == '"') { inQuotes = !inQuotes; hasArg = true; continue; }
            if (!inQuotes && c is ' ' or '\t')
            {
                if (hasArg) { result.Add(current.ToString()); current.Clear(); hasArg = false; }
                continue;
            }
            current.Append(c);
            hasArg = true;
        }
        if (hasArg) result.Add(current.ToString());
        return result;
    }
}
