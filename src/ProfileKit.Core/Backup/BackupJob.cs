using System.Globalization;
using ProfileKit.Core.Text;

namespace ProfileKit.Core.Backup;

/// <summary>Wie oft ein Backup-Job läuft.</summary>
public enum BackupFrequency { Daily, Weekly, Monthly, Logon }

/// <summary>Ablage einer Sicherung: Profilordner, Archiv <c>.pkprofile</c> (ZIP) oder <c>.pkprofile</c> mit 7-Zip (7z, maximale Kompression).</summary>
public enum BackupFormat { Folder, Archive, SevenZip }

/// <summary>
/// Zeitplan eines Backup-Jobs, wie er in der Aufgabenplanung angelegt wird.
/// </summary>
public sealed record BackupSchedule
{
    public BackupFrequency Frequency { get; init; } = BackupFrequency.Daily;

    /// <summary>Erster Lauf (Ortszeit); die Uhrzeit gilt für alle weiteren Läufe. Bei <see cref="BackupFrequency.Logon"/> ohne Bedeutung.</summary>
    public DateTime Start { get; init; } = DateTime.Today.AddHours(20);

    /// <summary>Täglich: alle n Tage. Wöchentlich: alle n Wochen.</summary>
    public int Interval { get; init; } = 1;

    /// <summary>Wöchentlich: an diesen Wochentagen.</summary>
    public IReadOnlyList<DayOfWeek> Days { get; init; } = [DayOfWeek.Monday];

    /// <summary>Monatlich: an diesem Tag (1–31; Monate ohne diesen Tag werden übersprungen).</summary>
    public int DayOfMonth { get; init; } = 1;

    /// <summary>Text für Liste und Protokoll, z. B. „Wöchentlich Mo, Fr um 20:00“.</summary>
    public string Describe()
    {
        var time = Start.ToString("HH:mm", CultureInfo.InvariantCulture);
        return Frequency switch
        {
            BackupFrequency.Daily when Interval <= 1 => Localizer.T("backup-when-daily", time),
            BackupFrequency.Daily => Localizer.T("backup-when-days", Interval, time),
            BackupFrequency.Weekly => Localizer.T(Interval <= 1 ? "backup-when-weekly" : "backup-when-weeks",
                string.Join(", ", OrderedDays(Days).Select(ShortDay)), time, Interval),
            BackupFrequency.Monthly => Localizer.T("backup-when-monthly", DayOfMonth, time),
            _ => Localizer.T("backup-when-logon"),
        };
    }

    /// <summary>Wochentage ab Montag sortiert, ohne Doppelte.</summary>
    public static IEnumerable<DayOfWeek> OrderedDays(IEnumerable<DayOfWeek> days) =>
        days.Distinct().OrderBy(d => ((int)d + 6) % 7);

    /// <summary>Kurzname in der aktuellen Sprache (Mo/Mon …).</summary>
    public static string ShortDay(DayOfWeek day) => Localizer.T("backup-day-" + DayKey(day));

    /// <summary>Kürzel für die Kommandozeile: mon, tue, wed, thu, fri, sat, sun.</summary>
    public static string DayKey(DayOfWeek day) => day.ToString()[..3].ToLowerInvariant();

    /// <summary>„mon,fri“ (auch deutsch „mo,fr“) → Wochentage.</summary>
    public static IReadOnlyList<DayOfWeek> ParseDays(string text)
    {
        var result = new List<DayOfWeek>();
        foreach (var part in text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var p = part.Trim().ToLowerInvariant();
            DayOfWeek? day = p switch
            {
                "mon" or "mo" or "monday" or "montag" => DayOfWeek.Monday,
                "tue" or "di" or "tuesday" or "dienstag" => DayOfWeek.Tuesday,
                "wed" or "mi" or "wednesday" or "mittwoch" => DayOfWeek.Wednesday,
                "thu" or "do" or "thursday" or "donnerstag" => DayOfWeek.Thursday,
                "fri" or "fr" or "friday" or "freitag" => DayOfWeek.Friday,
                "sat" or "sa" or "saturday" or "samstag" => DayOfWeek.Saturday,
                "sun" or "so" or "sunday" or "sonntag" => DayOfWeek.Sunday,
                _ => null,
            };
            if (day is null) throw new FormatException(Localizer.T("backup-bad-day", part));
            result.Add(day.Value);
        }
        return OrderedDays(result).ToList();
    }
}

/// <summary>
/// Backup-Job: erfasst die gewählten Module des angemeldeten Benutzers regelmäßig in einen Zielordner und behält
/// die neuesten <see cref="Keep"/> Versionen (älteste zuerst gelöscht). Angelegt als Aufgabe in der Aufgabenplanung
/// (<see cref="BackupTaskXml"/>).
/// </summary>
public sealed record BackupJob
{
    /// <summary>Ordner der Aufgaben in der Aufgabenplanung.</summary>
    public const string TaskFolder = @"\Win-ProfileKit\Backup\";

    public const int MaxKeep = 999;

    /// <summary>Name des Jobs = Name der Aufgabe und Präfix der Versionen.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Modul-IDs (auch Muster wie <c>windows.*</c>).</summary>
    public IReadOnlyList<string> Modules { get; init; } = [];

    /// <summary>Zielordner, in dem die Versionen liegen (lokal oder <c>\\Server\Freigabe</c>).</summary>
    public string Target { get; init; } = string.Empty;

    /// <summary>Anzahl der Versionen, die erhalten bleiben.</summary>
    public int Keep { get; init; } = 5;

    public BackupFormat Format { get; init; } = BackupFormat.Archive;

    public BackupSchedule Schedule { get; init; } = new();

    /// <summary>Mit höchsten Rechten ausführen (nur für Administratoren wirksam).</summary>
    public bool Highest { get; init; }

    /// <summary>Verpasste Läufe nachholen, sobald der Rechner wieder läuft.</summary>
    public bool CatchUp { get; init; } = true;

    /// <summary>Aufgabe ist aktiviert (nur zur Anzeige; in der Aufgabenplanung umschaltbar).</summary>
    public bool Enabled { get; init; } = true;

    private static readonly char[] BadNameChars = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    /// <summary>Fehlermeldungen; leer, wenn der Job angelegt werden kann.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        var name = Name.Trim();
        if (name.Length == 0) errors.Add(Localizer.T("backup-need-name"));
        else if (name.IndexOfAny(BadNameChars) >= 0 || name.Any(char.IsControl) || name.EndsWith('.'))
            errors.Add(Localizer.T("backup-bad-name", name));
        if (Modules.Count == 0) errors.Add(Localizer.T("backup-need-modules"));
        if (Target.Trim().Length == 0) errors.Add(Localizer.T("backup-need-target"));
        else if (!IsRooted(Target.Trim())) errors.Add(Localizer.T("backup-target-relative", Target));
        if (Keep < 1 || Keep > MaxKeep) errors.Add(Localizer.T("backup-bad-keep", MaxKeep));
        var s = Schedule;
        if (s.Interval < 1 || s.Interval > 365) errors.Add(Localizer.T("backup-bad-interval"));
        if (s.Frequency == BackupFrequency.Weekly && s.Days.Count == 0) errors.Add(Localizer.T("backup-need-days"));
        if (s.Frequency == BackupFrequency.Monthly && (s.DayOfMonth < 1 || s.DayOfMonth > 31)) errors.Add(Localizer.T("backup-bad-day-of-month"));
        return errors;
    }

    /// <summary><c>D:\…</c> oder <c>\\Server\Freigabe</c> – auch auf anderen Plattformen (Tests).</summary>
    private static bool IsRooted(string path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal)
        || (path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/');

    // ------------------------------------------------------------ Kommandozeile

    /// <summary>Argumente für <c>profilekit backup run</c> – so steht der Aufruf in der Aufgabe.</summary>
    public List<string> RunArgs()
    {
        var args = new List<string> { "backup", "run", "--name", Name.Trim(), "--modules", string.Join(',', Modules), "--out", Target.Trim(), "--keep", Keep.ToString(CultureInfo.InvariantCulture) };
        if (Format != BackupFormat.Folder) args.Add("--zip-only");
        if (Format == BackupFormat.SevenZip) args.Add("--7z");
        return args;
    }

    /// <summary>Argumente für <c>profilekit backup create</c> (Oberfläche → CLI).</summary>
    public List<string> CreateArgs()
    {
        var s = Schedule;
        var args = new List<string>
        {
            "backup", "create", "--name", Name.Trim(), "--modules", string.Join(',', Modules), "--out", Target.Trim(),
            "--keep", Keep.ToString(CultureInfo.InvariantCulture),
            "--format", FormatKey(Format),
            "--schedule", s.Frequency.ToString().ToLowerInvariant(),
        };
        if (s.Frequency != BackupFrequency.Logon)
        {
            args.AddRange(["--start", s.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), "--at", s.Start.ToString("HH:mm", CultureInfo.InvariantCulture)]);
        }
        if (s.Frequency is BackupFrequency.Daily or BackupFrequency.Weekly && s.Interval != 1)
            args.AddRange(["--every", s.Interval.ToString(CultureInfo.InvariantCulture)]);
        if (s.Frequency == BackupFrequency.Weekly)
            args.AddRange(["--days", string.Join(',', BackupSchedule.OrderedDays(s.Days).Select(BackupSchedule.DayKey))]);
        if (s.Frequency == BackupFrequency.Monthly)
            args.AddRange(["--day", s.DayOfMonth.ToString(CultureInfo.InvariantCulture)]);
        if (Highest) args.Add("--highest");
        if (!CatchUp) args.Add("--no-catch-up");
        return args;
    }

    /// <summary>
    /// Job aus den Optionen von <c>backup create</c> bzw. <c>backup run</c>. <paramref name="get"/> liefert den Wert einer
    /// Option (null = fehlt), <paramref name="has"/> prüft Schalter. Ungültige Werte → <see cref="FormatException"/>.
    /// </summary>
    public static BackupJob FromOptions(Func<string, string?> get, Func<string, bool> has)
    {
        var frequency = (get("schedule") ?? "daily").Trim().ToLowerInvariant() switch
        {
            "daily" or "täglich" => BackupFrequency.Daily,
            "weekly" or "wöchentlich" => BackupFrequency.Weekly,
            "monthly" or "monatlich" => BackupFrequency.Monthly,
            "logon" or "anmeldung" => BackupFrequency.Logon,
            var other => throw new FormatException(Localizer.T("backup-bad-schedule", other)),
        };

        var date = DateTime.Today;
        if (get("start") is { } startText && !DateTime.TryParseExact(startText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
            throw new FormatException(Localizer.T("backup-bad-date", startText));
        var time = TimeSpan.FromHours(20);
        if (get("at") is { } atText && !TimeSpan.TryParseExact(atText, ["h\\:mm", "hh\\:mm"], CultureInfo.InvariantCulture, out time))
            throw new FormatException(Localizer.T("backup-bad-time", atText));

        var format = (get("format") ?? (has("zip-only") ? (has("7z") ? "7z" : "zip") : "folder")).Trim().ToLowerInvariant() switch
        {
            "zip" or "archive" or "pkprofile" => BackupFormat.Archive,
            "7z" or "7zip" or "7-zip" or "sevenzip" => BackupFormat.SevenZip,
            "folder" or "ordner" => BackupFormat.Folder,
            var other => throw new FormatException(Localizer.T("backup-bad-format", other)),
        };

        return new BackupJob
        {
            Name = get("name")?.Trim() ?? string.Empty,
            Modules = (get("modules") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            Target = get("out")?.Trim() ?? string.Empty,
            Keep = ParseInt(get("keep"), 5),
            Format = format,
            Highest = has("highest"),
            CatchUp = !has("no-catch-up"),
            Schedule = new BackupSchedule
            {
                Frequency = frequency,
                Start = date.Date + time,
                Interval = ParseInt(get("every"), 1),
                Days = get("days") is { } days ? BackupSchedule.ParseDays(days) : [DayOfWeek.Monday],
                DayOfMonth = ParseInt(get("day"), 1),
            },
        };
    }

    /// <summary>Kürzel für <c>--format</c>: folder, zip, 7z.</summary>
    public static string FormatKey(BackupFormat format) => format switch
    {
        BackupFormat.Folder => "folder",
        BackupFormat.SevenZip => "7z",
        _ => "zip",
    };

    /// <summary>Anzeigetext des Formats (Liste, Protokoll).</summary>
    public static string FormatText(BackupFormat format) => Localizer.T("backup-format-" + FormatKey(format));

    private static int ParseInt(string? text, int fallback) =>
        text is null ? fallback
        : int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v
        : throw new FormatException(Localizer.T("backup-bad-number", text));
}
