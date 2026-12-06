using ProfileKit.Core.Backup;
using ProfileKit.Core.Text;

namespace ProfileKit.Core.Tests;

public class BackupTests
{
    private static BackupJob Sample(BackupSchedule schedule) => new()
    {
        Name = "Anna Täglich",
        Modules = ["notepadplusplus", "windows.*"],
        Target = @"\\nas\backup\Anna",
        Keep = 7,
        Format = BackupFormat.Folder,
        Schedule = schedule,
        Highest = true,
        CatchUp = false,
    };

    private static BackupJob RoundTripArgs(BackupJob job)
    {
        var args = job.CreateArgs();
        var options = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        for (var i = 2; i < args.Count; i++)
        {
            var name = args[i][2..];
            if (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) options[name] = args[++i];
            else options[name] = null;
        }
        return BackupJob.FromOptions(n => options.GetValueOrDefault(n), options.ContainsKey);
    }

    public static TheoryData<BackupSchedule> Schedules => new()
    {
        new BackupSchedule { Frequency = BackupFrequency.Daily, Start = new DateTime(2026, 12, 6, 20, 30, 0), Interval = 2 },
        new BackupSchedule { Frequency = BackupFrequency.Weekly, Start = new DateTime(2026, 12, 7, 7, 5, 0), Interval = 1, Days = [DayOfWeek.Friday, DayOfWeek.Monday] },
        new BackupSchedule { Frequency = BackupFrequency.Monthly, Start = new DateTime(2027, 1, 1, 23, 0, 0), DayOfMonth = 15 },
        new BackupSchedule { Frequency = BackupFrequency.Logon },
    };

    [Theory]
    [MemberData(nameof(Schedules))]
    public void Create_arguments_round_trip(BackupSchedule schedule)
    {
        var job = Sample(schedule);
        var back = RoundTripArgs(job);
        Assert.Equal(job.Name, back.Name);
        Assert.Equal(job.Modules, back.Modules);
        Assert.Equal(job.Target, back.Target);
        Assert.Equal(job.Keep, back.Keep);
        Assert.Equal(job.Format, back.Format);
        Assert.True(back.Highest);
        Assert.False(back.CatchUp);
        Assert.Equal(schedule.Frequency, back.Schedule.Frequency);
        if (schedule.Frequency != BackupFrequency.Logon) Assert.Equal(schedule.Start, back.Schedule.Start);
        if (schedule.Frequency == BackupFrequency.Weekly) Assert.Equal([DayOfWeek.Monday, DayOfWeek.Friday], back.Schedule.Days);
        if (schedule.Frequency == BackupFrequency.Monthly) Assert.Equal(15, back.Schedule.DayOfMonth);
        if (schedule.Frequency == BackupFrequency.Daily) Assert.Equal(2, back.Schedule.Interval);
    }

    [Theory]
    [MemberData(nameof(Schedules))]
    public void Task_xml_round_trip(BackupSchedule schedule)
    {
        var job = Sample(schedule);
        var xml = BackupTaskXml.Build(job, @"C:\Program Files\Win-ProfileKit\profilekit.exe", "S-1-5-21-1-1001", "de");
        var back = BackupTaskXml.Parse(xml);
        Assert.NotNull(back);
        Assert.Equal(job.Name, back!.Name);
        Assert.Equal(job.Modules, back.Modules);
        Assert.Equal(schedule.Frequency, back.Schedule.Frequency);
        if (schedule.Frequency != BackupFrequency.Logon) Assert.Equal(schedule.Start, back.Schedule.Start);
        Assert.True(back.Highest);
        Assert.False(back.CatchUp);
        Assert.Equal(@"C:\Program Files\Win-ProfileKit\profilekit.exe", BackupTaskXml.ProgramPath(xml));
        Assert.Contains("<LogonType>InteractiveToken</LogonType>", xml);
        Assert.Contains(@"<URI>\Win-ProfileKit\Backup\Anna Täglich</URI>", xml);
    }

    [Fact]
    public void Task_xml_action_runs_backup_hidden_with_quoted_arguments()
    {
        var job = Sample(new BackupSchedule()) with { Target = @"D:\Meine Backups\", Format = BackupFormat.Archive };
        var xml = BackupTaskXml.Build(job, @"C:\Tools\profilekit.exe", "S-1-5-21-1-1001", "en");
        var doc = System.Xml.Linq.XDocument.Parse(xml);
        var ns = doc.Root!.Name.Namespace;
        var exec = doc.Root.Element(ns + "Actions")!.Element(ns + "Exec")!;
        Assert.Equal("conhost.exe", exec.Element(ns + "Command")!.Value);
        var args = CommandLine.Split(exec.Element(ns + "Arguments")!.Value);
        Assert.Equal(["--headless", @"C:\Tools\profilekit.exe", "backup", "run", "--name", "Anna Täglich", "--modules", "notepadplusplus,windows.*",
            "--out", @"D:\Meine Backups\", "--keep", "7", "--zip-only", "--lang", "en"], args);
    }

    [Theory]
    [InlineData(BackupFormat.Folder, "folder")]
    [InlineData(BackupFormat.Archive, "zip")]
    [InlineData(BackupFormat.SevenZip, "7z")]
    public void Format_round_trips_through_create_and_run_arguments(BackupFormat format, string key)
    {
        var job = Sample(new BackupSchedule()) with { Format = format };
        var create = job.CreateArgs();
        Assert.Equal(key, create[create.IndexOf("--format") + 1]);
        Assert.Equal(format, RoundTripArgs(job).Format);

        var run = job.RunArgs();
        Assert.Equal(format != BackupFormat.Folder, run.Contains("--zip-only"));
        Assert.Equal(format == BackupFormat.SevenZip, run.Contains("--7z"));
        // backup run liest das Format aus --zip-only/--7z zurück
        var parsed = BackupJob.FromOptions(name => run.IndexOf("--" + name) is var i and >= 0 && i + 1 < run.Count ? run[i + 1] : null,
            name => run.Contains("--" + name));
        Assert.Equal(format, parsed.Format);
    }

    [Fact]
    public void Schedule_edited_in_task_scheduler_wins_over_stored_job()
    {
        var job = Sample(new BackupSchedule { Frequency = BackupFrequency.Daily, Start = new DateTime(2026, 12, 6, 20, 0, 0) });
        var doc = System.Xml.Linq.XDocument.Parse(BackupTaskXml.Build(job, @"C:\p\profilekit.exe", "S-1", "de"));
        var ns = doc.Root!.Name.Namespace;
        var trigger = doc.Root.Element(ns + "Triggers")!.Element(ns + "CalendarTrigger")!;
        trigger.Element(ns + "StartBoundary")!.Value = "2026-12-06T06:15:00";
        trigger.Element(ns + "ScheduleByDay")!.Element(ns + "DaysInterval")!.Value = "3";
        var settings = doc.Root.Element(ns + "Settings")!;
        settings.Element(ns + "StartWhenAvailable")!.Value = "true";
        settings.Element(ns + "Enabled")!.Value = "false";
        var back = BackupTaskXml.Parse(doc.ToString())!;
        Assert.Equal(3, back.Schedule.Interval);
        Assert.Equal(new DateTime(2026, 12, 6, 6, 15, 0), back.Schedule.Start);
        Assert.True(back.CatchUp);
        Assert.False(back.Enabled);
    }

    [Fact]
    public void Task_without_job_data_is_not_a_backup_job()
    {
        Assert.Null(BackupTaskXml.Parse("<Task xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><Actions /></Task>"));
        Assert.Null(BackupTaskXml.Parse("kein xml"));
    }

    [Fact]
    public void Validation_reports_bad_values()
    {
        var bad = new BackupJob { Name = "a/b", Target = "relative", Keep = 0, Schedule = new BackupSchedule { Frequency = BackupFrequency.Weekly, Days = [] } };
        var errors = bad.Validate();
        Assert.Equal(5, errors.Count);   // Name, Module, Ziel, Versionen, Wochentage
        Assert.Empty(Sample(new BackupSchedule()).Validate());
    }

    [Fact]
    public void Describes_schedules_in_both_languages()
    {
        var weekly = new BackupSchedule { Frequency = BackupFrequency.Weekly, Start = new DateTime(2026, 1, 1, 7, 5, 0), Days = [DayOfWeek.Sunday, DayOfWeek.Monday] };
        var days = BackupSchedule.ShortDay(DayOfWeek.Monday) + ", " + BackupSchedule.ShortDay(DayOfWeek.Sunday);
        Assert.Equal(Localizer.T("backup-when-weekly", days, "07:05", 1), weekly.Describe());
        Assert.Equal("Wöchentlich {0} um {1}", Localizer.German["backup-when-weekly"]);
        Assert.Equal("Sun", Localizer.English["backup-day-sun"]);
        Assert.Equal([DayOfWeek.Monday, DayOfWeek.Friday], BackupSchedule.ParseDays("fr, Mo"));
        Assert.Throws<FormatException>(() => BackupSchedule.ParseDays("xyz"));
    }

    [Fact]
    public void Rotation_keeps_the_newest_versions_and_ignores_other_entries()
    {
        using var root = new TempRoot();
        var dir = root.Path;
        Directory.CreateDirectory(Path.Combine(dir, "Anna_2026-12-01_200000"));
        File.WriteAllText(Path.Combine(dir, "Anna_2026-12-02_200000.pkprofile"), "x");
        Directory.CreateDirectory(Path.Combine(dir, "Anna_2026-12-03_200000"));
        File.WriteAllText(Path.Combine(dir, "Anna_2026-12-04_200000.pkprofile"), "x");
        Directory.CreateDirectory(Path.Combine(dir, "Anna_Ordner"));                       // kein Zeitstempel
        File.WriteAllText(Path.Combine(dir, "Annabell_2026-11-01_200000.pkprofile"), "x"); // anderer Job
        File.WriteAllText(Path.Combine(dir, "notizen.txt"), "x");

        var versions = BackupRotation.Find(dir, "Anna");
        Assert.Equal(4, versions.Count);
        var surplus = BackupRotation.Surplus(versions, 2);
        Assert.Equal(["Anna_2026-12-01_200000", "Anna_2026-12-02_200000.pkprofile"], surplus.Select(v => Path.GetFileName(v.Path)));
        foreach (var v in surplus) BackupRotation.Delete(v);

        Assert.Equal(2, BackupRotation.Find(dir, "Anna").Count);
        Assert.True(Directory.Exists(Path.Combine(dir, "Anna_Ordner")));
        Assert.True(File.Exists(Path.Combine(dir, "Annabell_2026-11-01_200000.pkprofile")));
        Assert.True(File.Exists(Path.Combine(dir, "notizen.txt")));
        Assert.Empty(BackupRotation.Surplus(BackupRotation.Find(dir, "Anna"), 5));
    }

    [Fact]
    public void Version_names_parse_back()
    {
        var created = new DateTime(2026, 12, 6, 20, 15, 30);
        var name = BackupRotation.VersionName("Anna", created);
        Assert.Equal("Anna_2026-12-06_201530", name);
        Assert.Equal(created, BackupRotation.ParseVersion("Anna", name + ".pkprofile"));
        Assert.Null(BackupRotation.ParseVersion("Ann", name));
    }

    [Theory]
    [InlineData("einfach")]
    [InlineData("mit Leerzeichen")]
    [InlineData(@"C:\Ordner mit Leer\")]
    [InlineData("\"zitiert\"")]
    [InlineData(@"a\\b\""c")]
    [InlineData("")]
    public void Command_line_quoting_round_trips(string arg)
    {
        Assert.Equal(["x", arg, "y"], CommandLine.Split(CommandLine.Join(["x", arg, "y"])));
    }
}
