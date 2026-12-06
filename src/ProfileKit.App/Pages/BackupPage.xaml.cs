using System.Collections.ObjectModel;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using ProfileKit.App.Services;
using ProfileKit.Core.Backup;
using ProfileKit.Core.Text;
using ProfileKit.Windows;

namespace ProfileKit.App.Pages;

/// <summary>
/// Tools → Backup (SPEC 4.12): Backup-Jobs der Aufgabenplanung anzeigen, anlegen, ändern, sofort ausführen und löschen.
/// Die Module kommen immer aus der Auswahl auf „Erfassen“ (Knopf „Backup-Job erstellen …“). Anlegen, Ausführen und
/// Löschen laufen über <c>profilekit backup …</c>, gelesen wird direkt über <see cref="BackupTasks"/>.
/// </summary>
public sealed partial class BackupPage : Page
{
    private readonly ObservableCollection<BackupJobItem> _jobs = [];
    private readonly List<ToggleButton> _dayButtons = [];
    private Dictionary<string, string> _displayNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Module des Formulars.</summary>
    private IReadOnlyList<string> _modules = [];

    /// <summary>Name der Aufgabe, die gerade bearbeitet wird; null = neuer Job.</summary>
    private string? _editing;

    private int _loadRun;

    private static readonly BackupFrequency[] Frequencies = [BackupFrequency.Daily, BackupFrequency.Weekly, BackupFrequency.Monthly, BackupFrequency.Logon];
    private static readonly BackupFormat[] Formats = [BackupFormat.Archive, BackupFormat.SevenZip, BackupFormat.Folder];

    public BackupPage()
    {
        InitializeComponent();
        JobList.ItemsSource = _jobs;
        FormatBox.ItemsSource = new[] { Localizer.T("ui-backup-format-zip"), Localizer.T("ui-backup-format-7z"), Localizer.T("ui-backup-format-folder") };
        FrequencyBox.ItemsSource = new[]
        {
            Localizer.T("ui-backup-daily"), Localizer.T("ui-backup-weekly"), Localizer.T("ui-backup-monthly"), Localizer.T("ui-backup-logon"),
        };
        // Wochentage ab Montag
        foreach (var day in BackupSchedule.OrderedDays(Enum.GetValues<DayOfWeek>()))
        {
            var button = new ToggleButton { Content = BackupSchedule.ShortDay(day), Tag = day, MinWidth = 44 };
            button.Checked += (_, _) => UpdateScheduleText();
            button.Unchecked += (_, _) => UpdateScheduleText();
            _dayButtons.Add(button);
            DaysPanel.Children.Add(button);
        }
        StartDateBox.DateChanged += (_, _) => UpdateScheduleText();
        TimeBox.SelectedTimeChanged += (_, _) => UpdateScheduleText();
        IntervalBox.ValueChanged += (_, _) => UpdateScheduleText();
        DayOfMonthBox.ValueChanged += (_, _) => UpdateScheduleText();
        Loaded += (_, _) => OnLoaded();
    }

    private void OnLoaded()
    {
        _displayNames = Data.LoadCatalog().Rules.ToDictionary(r => r.Id, r => r.DisplayName, StringComparer.OrdinalIgnoreCase);
        if (BackupDraft.IsNew && BackupDraft.Pending is { } draft)
        {
            BackupDraft.IsNew = false;
            FillForm(null, new BackupJob { Name = draft.Name, Modules = draft.Modules, Target = draft.Target, Format = draft.Format });
        }
        else
        {
            FillForm(null, new BackupJob { Name = Environment.UserName, Target = DefaultTarget() });
        }
        _ = LoadJobsAsync();
    }

    private static string DefaultTarget() =>
        Path.Combine(UiSettings.Load().LastProfileFolder
                     ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Win-ProfileKit"), "Backup");

    // ------------------------------------------------------------ Liste

    private async Task LoadJobsAsync(string? select = null)
    {
        var run = ++_loadRun;
        ListRing.IsActive = true;
        EmptyHint.Text = Localizer.T("ui-backup-loading");
        IReadOnlyList<BackupTaskEntry> entries;
        try
        {
            entries = await Task.Run(BackupTasks.List);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
        {
            if (run != _loadRun) return;
            ListRing.IsActive = false;
            _jobs.Clear();
            EmptyHint.Text = ex.Message;
            return;
        }
        if (run != _loadRun) return;

        select ??= (JobList.SelectedItem as BackupJobItem)?.Entry.TaskName;
        _jobs.Clear();
        foreach (var e in entries) _jobs.Add(ToItem(e));
        ListRing.IsActive = false;
        EmptyHint.Text = _jobs.Count == 0 ? Localizer.T("ui-backup-empty") : string.Empty;
        JobList.SelectedItem = _jobs.FirstOrDefault(j => j.Entry.TaskName.Equals(select, StringComparison.OrdinalIgnoreCase));
        UpdateButtons();
    }

    private BackupJobItem ToItem(BackupTaskEntry e)
    {
        if (e.Job is not { } job)
            return new BackupJobItem { Entry = e, Title = e.TaskName, Line1 = Localizer.T("ui-backup-unreadable"), Line2 = string.Empty, Line3 = string.Empty };

        var title = e.TaskName + (job.Enabled ? string.Empty : "  " + Localizer.T("backup-disabled"));
        var next = job.Enabled && e.NextRun is { } n ? n.ToString("g") : "–";
        var line1 = Localizer.T("ui-backup-item-when", job.Schedule.Describe(), next);
        var line2 = Localizer.T("ui-backup-item-target", job.Target, job.Keep,
            BackupJob.FormatText(job.Format), ModuleNames(job.Modules));

        var status = BackupStatus.Load(e.TaskName);
        var line3 = status is null
            ? Localizer.T("ui-backup-item-never")
            : Localizer.T("ui-backup-item-last", status.LastRunUtc.ToLocalTime().ToString("g"),
                Localizer.T(status.ExitCode switch { 0 => "ui-backup-result-ok", 2 => "ui-backup-result-partial", _ => "ui-backup-result-error" }));
        var warning = status is { ExitCode: not 0 and not 2 } ? status.Message ?? string.Empty : string.Empty;
        if (e.ProgramPath is { } program && !File.Exists(program))
            warning = (warning.Length > 0 ? warning + " · " : string.Empty) + Localizer.T("backup-program-missing", program);
        return new BackupJobItem { Entry = e, Title = title, Line1 = line1, Line2 = line2, Line3 = line3, Warning = warning };
    }

    /// <summary>„Notepad++, 7-Zip, Windows: Explorer“ – höchstens sechs, danach „+n“.</summary>
    private string ModuleNames(IReadOnlyList<string> modules)
    {
        var names = modules.Select(m => _displayNames.GetValueOrDefault(m, m)).ToList();
        return names.Count <= 6 ? string.Join(", ", names) : string.Join(", ", names.Take(6)) + " " + Localizer.T("ui-backup-more", names.Count - 6);
    }

    private BackupJobItem? Selected => JobList.SelectedItem as BackupJobItem;

    private void Job_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void Job_DoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e) => Edit_Click(sender, e);

    private void UpdateButtons()
    {
        var item = Selected;
        var readable = item?.Entry.Job is not null;
        EditButton.IsEnabled = RunButton.IsEnabled = TargetButton.IsEnabled = readable;
        LogButton.IsEnabled = item is not null && File.Exists(BackupStatus.LogPath(item.Entry.TaskName));
        DeleteButton.IsEnabled = item is not null;
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadJobsAsync();

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is { Entry.Job: { } job } item) FillForm(item.Entry.TaskName, job);
    }

    private async void RunNow_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { Entry.Job: { } job } item) return;
        var args = job.RunArgs();
        args[args.IndexOf("--name") + 1] = item.Entry.TaskName;   // Status/Protokoll gehören zur Aufgabe
        await App.Window!.RunCliAsync(args);
        await LoadJobsAsync();
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is { } item) Open(BackupStatus.LogPath(item.Entry.TaskName));
    }

    private async void OpenTarget_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { Entry.Job: { } job }) return;
        if (Directory.Exists(job.Target)) Open(job.Target);
        else await App.Window!.ShowMessageAsync(Localizer.T("ui-nav-backup"), Localizer.T("ui-backup-target-missing", job.Target));
    }

    private static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) return;
        var name = item.Entry.TaskName;
        if (!await App.Window!.ConfirmAsync(Localizer.T("ui-backup-delete"), Localizer.T("ui-backup-delete-confirm", name), Localizer.T("ui-backup-delete")))
            return;
        if (await App.Window!.RunCliAsync(["backup", "delete", "--name", name]) == 0 && string.Equals(_editing, name, StringComparison.OrdinalIgnoreCase))
            New_Click(sender, e);
        await LoadJobsAsync();
    }

    // ------------------------------------------------------------ Formular

    private void FillForm(string? editing, BackupJob job)
    {
        _editing = editing;
        _modules = job.Modules;
        FormTitle.Text = editing is null ? Localizer.T("ui-backup-form-new") : Localizer.T("ui-backup-form-edit", editing);
        NameBox.Text = job.Name;
        TargetBox.Text = job.Target;
        FormatBox.SelectedIndex = Math.Max(0, Array.IndexOf(Formats, job.Format));
        KeepBox.Value = job.Keep;
        var s = job.Schedule;
        StartDateBox.Date = new DateTimeOffset(s.Start.Date);
        TimeBox.SelectedTime = s.Start.TimeOfDay;
        IntervalBox.Value = s.Interval;
        DayOfMonthBox.Value = s.DayOfMonth;
        foreach (var b in _dayButtons) b.IsChecked = s.Days.Contains((DayOfWeek)b.Tag);
        CatchUpBox.IsChecked = job.CatchUp;
        HighestBox.IsChecked = job.Highest;
        FrequencyBox.SelectedIndex = Array.IndexOf(Frequencies, s.Frequency);
        SaveButton.Content = Localizer.T(editing is null ? "ui-backup-save" : "ui-backup-save-changes");
        UpdateModules();
        UpdateFrequency();
    }

    private void UpdateModules()
    {
        ModulesText.Text = _modules.Count == 0
            ? Localizer.T("ui-backup-no-modules")
            : Localizer.T("ui-backup-modules", _modules.Count, ModuleNames(_modules));
        TakeSelectionButton.Visibility = _editing is not null && BackupDraft.Pending is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Frequency_Changed(object sender, SelectionChangedEventArgs e) => UpdateFrequency();

    /// <summary>Nur die Felder zeigen, die zum Zeitplan passen.</summary>
    private void UpdateFrequency()
    {
        var f = CurrentFrequency;
        var timed = f != BackupFrequency.Logon;
        StartDateBox.Visibility = TimeBox.Visibility = timed ? Visibility.Visible : Visibility.Collapsed;
        IntervalBox.Visibility = f is BackupFrequency.Daily or BackupFrequency.Weekly ? Visibility.Visible : Visibility.Collapsed;
        IntervalBox.Header = Localizer.T(f == BackupFrequency.Weekly ? "ui-backup-every-weeks" : "ui-backup-every-days");
        DayOfMonthBox.Visibility = f == BackupFrequency.Monthly ? Visibility.Visible : Visibility.Collapsed;
        DaysPanel.Visibility = f == BackupFrequency.Weekly ? Visibility.Visible : Visibility.Collapsed;
        UpdateScheduleText();
    }

    private BackupFrequency CurrentFrequency => Frequencies[Math.Max(0, FrequencyBox.SelectedIndex)];

    private void UpdateScheduleText()
    {
        if (FrequencyBox.SelectedIndex < 0) return;
        var job = FormJob();
        ScheduleText.Text = Localizer.T("ui-backup-schedule-preview", job.Schedule.Describe())
                            + (job.Schedule.Frequency == BackupFrequency.Monthly && job.Schedule.DayOfMonth > 28 ? " " + Localizer.T("ui-backup-day-of-month-hint") : string.Empty);
    }

    /// <summary>Job aus den Feldern des Formulars.</summary>
    private BackupJob FormJob()
    {
        var date = StartDateBox.Date?.Date ?? DateTime.Today;
        var time = TimeBox.SelectedTime ?? TimeSpan.FromHours(20);
        return new BackupJob
        {
            Name = NameBox.Text.Trim(),
            Modules = _modules,
            Target = TargetBox.Text.Trim(),
            Keep = double.IsNaN(KeepBox.Value) ? 5 : (int)KeepBox.Value,
            Format = Formats[Math.Max(0, FormatBox.SelectedIndex)],
            Highest = HighestBox.IsChecked == true,
            CatchUp = CatchUpBox.IsChecked == true,
            Schedule = new BackupSchedule
            {
                Frequency = CurrentFrequency,
                Start = date + new TimeSpan(time.Hours, time.Minutes, 0),
                Interval = double.IsNaN(IntervalBox.Value) ? 1 : (int)IntervalBox.Value,
                Days = _dayButtons.Where(b => b.IsChecked == true).Select(b => (DayOfWeek)b.Tag).ToList(),
                DayOfMonth = double.IsNaN(DayOfMonthBox.Value) ? 1 : (int)DayOfMonthBox.Value,
            },
        };
    }

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (await Pickers.PickFolderAsync(App.Window!) is { } folder) TargetBox.Text = folder;
    }

    private void TakeSelection_Click(object sender, RoutedEventArgs e)
    {
        if (BackupDraft.Pending is not { } draft) return;
        _modules = draft.Modules;
        UpdateModules();
    }

    private void ToCapture_Click(object sender, RoutedEventArgs e) => App.Window!.NavigateTo("capture");

    private void New_Click(object sender, RoutedEventArgs e)
    {
        JobList.SelectedItem = null;
        var draft = BackupDraft.Pending;
        FillForm(null, new BackupJob
        {
            Name = draft?.Name ?? Environment.UserName,
            Modules = draft?.Modules ?? [],
            Target = draft?.Target ?? DefaultTarget(),
            Format = draft?.Format ?? BackupFormat.Archive,
        });
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var title = Localizer.T("ui-nav-backup");
        var job = FormJob();
        var errors = job.Validate();
        if (errors.Count > 0) { await App.Window!.ShowMessageAsync(title, string.Join("\n", errors)); return; }

        var args = job.CreateArgs();
        var sameName = _editing is not null && _editing.Equals(job.Name, StringComparison.OrdinalIgnoreCase);
        if (_jobs.Any(j => j.Entry.TaskName.Equals(job.Name, StringComparison.OrdinalIgnoreCase)) && !sameName)
        {
            if (!await App.Window!.ConfirmAsync(title, Localizer.T("ui-backup-overwrite", job.Name), Localizer.T("ui-overwrite"))) return;
            args.Add("--force");
        }
        if (sameName) args.Add("--force");
        else if (_editing is not null) { args.Add("--replace"); args.Add(_editing); }

        if (await App.Window!.RunCliAsync(args) != 0) return;
        FillForm(job.Name, job);
        await LoadJobsAsync(job.Name);
    }
}
