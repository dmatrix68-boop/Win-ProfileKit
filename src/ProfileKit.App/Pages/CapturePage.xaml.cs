using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ProfileKit.App.Services;
using ProfileKit.Core.Backup;
using ProfileKit.Core.Inventory;
using ProfileKit.Core.Model;
using ProfileKit.Core.Packaging;
using ProfileKit.Core.Paths;
using ProfileKit.Core.Registry;
using ProfileKit.Core.Text;
using ProfileKit.Windows;

namespace ProfileKit.App.Pages;

/// <summary>Woher erfasst wird: dieser PC, eine VHDX oder ein anderer Rechner im Netzwerk.</summary>
public enum CaptureSourceKind { Local, Vhdx, Remote }

public sealed partial class CapturePage : Page
{
    private readonly ObservableCollection<SelectableItem> _modules = [];
    private readonly List<SelectableItem> _all = [];
    private readonly HashSet<string> _withSettings = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string?> _wingetByModule = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, ModuleRule> _rules = new(StringComparer.OrdinalIgnoreCase);
    private bool _probed;
    private int _probeRun;
    private string? _autoName;
    private bool _fillingUsers;

    /// <summary>Pfad, für den die Benutzerliste zuletzt geladen wurde (VHDX bzw. Netzwerk).</summary>
    private string? _connectedPath;

    public CapturePage()
    {
        InitializeComponent();
        ModuleList.ItemsSource = _modules;
        SourceKind.ItemsSource = new[] { Localizer.T("ui-source-local"), Localizer.T("ui-source-vhdx"), Localizer.T("ui-source-remote") };
        OutputBox.ItemsSource = new[] { Localizer.T("ui-output-folder"), Localizer.T("ui-output-both"), Localizer.T("ui-output-zip") };
        OutputBox.SelectedIndex = Math.Clamp(UiSettings.Load().CaptureOutput, 0, 2);
        SevenZipOption.Init(SevenZipBox, OutputBox);
        Loaded += (_, _) => Load();
    }

    private CaptureSourceKind Kind => (CaptureSourceKind)Math.Max(0, SourceKind.SelectedIndex);

    private void Load()
    {
        if (_all.Count > 0) return;
        var catalog = Data.LoadCatalog();
        foreach (var rule in catalog.Rules.OrderBy(r => r.IsWindowsModule).ThenBy(r => r.DisplayName, StringComparer.CurrentCultureIgnoreCase))
        {
            _all.Add(new SelectableItem
            {
                Id = rule.Id,
                Title = rule.DisplayName,
                Subtitle = rule.Id + (rule.WingetId is null ? "" : " · " + rule.WingetId) + (rule.ContainsKeyfiles ? " · Keyfile" : ""),
            });
        }
        _wingetByModule = catalog.Rules.ToDictionary(r => r.Id, r => r.WingetId, StringComparer.OrdinalIgnoreCase);
        _rules = catalog.Rules.ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);
        ApplyFilter();

        var defaultFolder = UiSettings.Load().LastProfileFolder
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Win-ProfileKit");
        FolderBox.Text = Path.Combine(defaultFolder, Environment.UserName);
        NameBox.Text = Environment.UserName;
        _autoName = Environment.UserName;

        SourceKind.SelectedIndex = 0;   // füllt die Benutzer dieses PCs und prüft die Quelle
    }

    // ------------------------------------------------------------ Quelle wählen

    /// <summary>Wechsel zwischen diesem PC, VHDX und Netzwerk: Pfadzeile ein-/ausblenden, Benutzerliste neu füllen.</summary>
    private void SourceKind_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_all.Count == 0) return;
        var kind = Kind;
        SourcePathPanel.Visibility = kind == CaptureSourceKind.Local ? Visibility.Collapsed : Visibility.Visible;
        SourceHint.Visibility = SourcePathPanel.Visibility;
        _connectedPath = null;
        SourcePathBox.Text = string.Empty;
        switch (kind)
        {
            case CaptureSourceKind.Vhdx:
                SourcePathBox.Header = Localizer.T("ui-vhdx-file");
                SourcePathBox.PlaceholderText = @"D:\Hyper-V\Test-VM\Virtual Hard Disks\Test-VM.vhdx";
                SourceBrowseButton.Visibility = Visibility.Visible;
                SourceHint.Text = Localizer.T("ui-vhdx-text");
                break;
            case CaptureSourceKind.Remote:
                SourcePathBox.Header = Localizer.T("ui-remote-path");
                SourcePathBox.PlaceholderText = @"\\ALT-PC  oder  \\ALT-PC\C$";
                SourceBrowseButton.Visibility = Visibility.Collapsed;
                SourceHint.Text = Localizer.T("ui-remote-text");
                break;
        }

        if (kind == CaptureSourceKind.Local) FillLocalUsers();
        else FillUsers([], Localizer.T("ui-source-not-connected"));
    }

    private void FillLocalUsers()
    {
        var names = new List<string> { Environment.UserName };
        try
        {
            names.AddRange(UserProfiles.List().Select(p => p.UserName)
                .Where(n => !n.Equals(Environment.UserName, StringComparison.OrdinalIgnoreCase)));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException) { }
        FillUsers(names, null);
    }

    /// <summary>Füllt die Benutzerauswahl; der aktuelle Benutzer dieses PCs erscheint als „Aktueller Benutzer (…)“.</summary>
    private void FillUsers(IReadOnlyList<string> names, string? placeholder)
    {
        _fillingUsers = true;
        SourceBox.Items.Clear();
        foreach (var n in names)
        {
            var label = Kind == CaptureSourceKind.Local && n.Equals(Environment.UserName, StringComparison.OrdinalIgnoreCase)
                ? Localizer.T("ui-current-user", n) : n;
            SourceBox.Items.Add(new ComboBoxItem { Content = label, Tag = n });
        }
        SourceBox.PlaceholderText = placeholder ?? string.Empty;
        SourceBox.IsEnabled = names.Count > 0;
        _fillingUsers = false;
        if (names.Count > 0) SourceBox.SelectedIndex = 0;   // löst Source_Changed aus
        else ResetProbe(placeholder);
    }

    /// <summary>Gewählter Benutzer; null = keiner (Quelle noch nicht verbunden).</summary>
    private string? SelectedUser => (SourceBox.SelectedItem as ComboBoxItem)?.Tag as string;

    private async void BrowseSource_Click(object sender, RoutedEventArgs e)
    {
        if (Kind == CaptureSourceKind.Vhdx && await Pickers.PickFileAsync(App.Window!, ".vhdx", ".avhdx", ".vhd") is { } file)
        {
            SourcePathBox.Text = file;
            await ConnectAsync();
        }
    }

    private async void Connect_Click(object sender, RoutedEventArgs e) => await ConnectAsync();

    private async void SourcePath_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key != global::Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        await ConnectAsync();
    }

    /// <summary>VHDX einbinden bzw. Netzwerkquelle öffnen, Benutzer auslesen, wieder freigeben.</summary>
    private async Task ConnectAsync()
    {
        var path = SourcePathBox.Text.Trim();
        if (path.Length == 0) return;
        var kind = Kind;
        ProbeRing.IsActive = true;
        ProbeText.Text = Localizer.T(kind == CaptureSourceKind.Vhdx ? "vhdx-mounting" : "remote-opening", path);
        try
        {
            var users = await Task.Run(() =>
            {
                using var source = OpenOffline(kind, path);
                return source.Users.Select(u => u.UserName).ToList();
            });
            _connectedPath = path;
            FillUsers(users, Localizer.T("ui-source-no-users"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
                                       or System.Security.SecurityException or System.ComponentModel.Win32Exception or TimeoutException)
        {
            _connectedPath = null;
            FillUsers([], Localizer.T("ui-source-not-connected"));
            ProbeText.Text = ex.Message;
        }
        finally
        {
            ProbeRing.IsActive = false;
        }
    }

    private static OfflineWindowsSource OpenOffline(CaptureSourceKind kind, string path) =>
        kind == CaptureSourceKind.Vhdx ? VhdxImage.Mount(path) : RemoteWindowsSource.Open(path);

    private void Source_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingUsers) return;
        // Name und Zielordner folgen dem Benutzer, solange sie nicht von Hand geändert wurden
        var user = SelectedUser;
        if (user is not null && _autoName is not null && NameBox.Text == _autoName)
        {
            var folder = FolderBox.Text.Trim().TrimEnd('\\');
            if (Path.GetFileName(folder) == _autoName && Path.GetDirectoryName(folder) is { Length: > 0 } parent)
                FolderBox.Text = Path.Combine(parent, user);
            NameBox.Text = user;
            _autoName = user;
        }
        _ = ProbeAsync();
    }

    // ------------------------------------------------- Liste je nach Quelle

    private void SelectAll_Click(object sender, RoutedEventArgs e) { foreach (var m in _modules) m.IsSelected = true; }
    private void SelectNone_Click(object sender, RoutedEventArgs e) { foreach (var m in _modules) m.IsSelected = false; }
    private void SelectWindows_Click(object sender, RoutedEventArgs e)
    {
        foreach (var m in _modules.Where(m => m.Id.StartsWith("windows.", StringComparison.OrdinalIgnoreCase))) m.IsSelected = true;
    }

    /// <summary>
    /// Dieser PC: per winget installierte Programme. VHDX/Netzwerk: winget gibt es dort nicht – dann die Programme,
    /// zu denen die Quelle Einstellungen hat.
    /// </summary>
    private async void SelectInstalled_Click(object sender, RoutedEventArgs e)
    {
        if (Kind != CaptureSourceKind.Local)
        {
            foreach (var m in _modules.Where(m => _withSettings.Contains(m.Id))) m.IsSelected = true;
            return;
        }
        InstalledButton.IsEnabled = false;
        InventoryRing.IsActive = true;
        try
        {
            var installed = await Task.Run(() => new WingetClient().ListInstalled().Select(p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase));
            foreach (var m in _modules)
                if (_wingetByModule.GetValueOrDefault(m.Id) is { } id && installed.Contains(id)) m.IsSelected = true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException or System.ComponentModel.Win32Exception)
        {
            await App.Window!.ShowMessageAsync(Localizer.T("ui-error"), ex.Message);
        }
        finally
        {
            InstalledButton.IsEnabled = true;
            InventoryRing.IsActive = false;
        }
    }

    private void Filter_Click(object sender, RoutedEventArgs e) => ApplyFilter();

    /// <summary>Zeigt alle Regeln oder nur die, zu denen die Quelle Einstellungen hat; Windows-Module immer.</summary>
    private void ApplyFilter()
    {
        var onlyPresent = FilterBox.IsChecked == true && _probed;
        var visible = _all.Where(m => !onlyPresent || m.Id.StartsWith("windows.", StringComparison.OrdinalIgnoreCase) || _withSettings.Contains(m.Id)).ToList();
        foreach (var hidden in _all.Except(visible)) hidden.IsSelected = false;   // Ausgeblendetes nicht heimlich erfassen
        _modules.Clear();
        foreach (var m in visible) _modules.Add(m);
    }

    private void ResetProbe(string? text)
    {
        _probeRun++;
        _probed = false;
        _withSettings.Clear();
        foreach (var m in _all) m.Status = string.Empty;
        ProbeRing.IsActive = false;
        ProbeText.Text = text ?? string.Empty;
        ApplyFilter();
    }

    /// <summary>
    /// Prüft für den gewählten Benutzer der Quelle, zu welchen Programmen Einstellungen existieren (nur Existenz von
    /// Dateien und Registry-Schlüsseln). VHDX/Netzwerk werden dafür kurz geöffnet und wieder freigegeben.
    /// </summary>
    private async Task ProbeAsync()
    {
        if (_all.Count == 0) return;
        var user = SelectedUser;
        if (user is null) { ResetProbe(null); return; }
        var run = ++_probeRun;
        var kind = Kind;
        var path = _connectedPath;

        ProbeRing.IsActive = true;
        ProbeText.Text = Localizer.T("ui-capture-probing");
        var rules = _rules.Values.Where(r => !r.IsWindowsModule).ToList();
        (HashSet<string> Found, bool FilesOnly) result;
        try
        {
            result = await Task.Run(() => kind == CaptureSourceKind.Local
                ? ProbeLocal(rules, user.Equals(Environment.UserName, StringComparison.OrdinalIgnoreCase) ? null : user)
                : ProbeOffline(rules, kind, path!, user));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
                                       or System.Security.SecurityException or System.ComponentModel.Win32Exception or TimeoutException)
        {
            if (run != _probeRun) return;
            ProbeRing.IsActive = false;
            ProbeText.Text = ex.Message;
            return;
        }
        if (run != _probeRun) return;   // Quelle oder Benutzer wurde inzwischen gewechselt

        _withSettings.Clear();
        _withSettings.UnionWith(result.Found);
        _probed = true;
        foreach (var m in _all.Where(m => !m.Id.StartsWith("windows.", StringComparison.OrdinalIgnoreCase)))
            m.Status = "  ·  " + Localizer.T(_withSettings.Contains(m.Id) ? "ui-status-found" : "ui-status-none");
        ProbeRing.IsActive = false;
        ProbeText.Text = Localizer.T("ui-capture-probe-status", result.Found.Count, rules.Count)
                         + (result.FilesOnly ? " " + Localizer.T("ui-capture-probe-files-only") : string.Empty);
        ApplyFilter();
    }

    private static (HashSet<string> Found, bool FilesOnly) ProbeLocal(IReadOnlyList<ModuleRule> rules, string? userName)
    {
        UserTarget? target = null;
        try
        {
            if (userName is null) target = UserTarget.OpenCurrent();
            else
            {
                try { target = UserTarget.OpenUser(userName, writable: false); }
                catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException) { /* ohne Adminrechte: nur Dateien prüfen */ }
            }

            UserContext context;
            if (target is not null) context = target.Context;
            else
            {
                var profile = UserProfiles.Find(userName!) ?? throw new ArgumentException(Localizer.T("user-not-found", userName!));
                context = UserProfiles.BuildContext(profile.UserName, profile.ProfilePath, profile.Sid);
            }
            return (Check(rules, context, target?.Registry), target is null);
        }
        finally
        {
            target?.Dispose();
        }
    }

    private static (HashSet<string> Found, bool FilesOnly) ProbeOffline(IReadOnlyList<ModuleRule> rules, CaptureSourceKind kind, string path, string userName)
    {
        using var source = OpenOffline(kind, path);
        using var target = source.OpenUser(userName);
        return (Check(rules, target.Context, target.Registry), false);
    }

    private static HashSet<string> Check(IReadOnlyList<ModuleRule> rules, UserContext context, IRegistryBackend? registry)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in rules)
            if (SettingsProbe.HasSettings(rule, context, registry)) found.Add(rule.Id);
        return found;
    }

    // ------------------------------------------------------------ Erfassen

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (await Pickers.PickFolderAsync(App.Window!) is { } folder) FolderBox.Text = folder;
    }

    /// <summary>Quellargumente für die CLI; false (mit Meldung), wenn VHDX/Netzwerk noch nicht verbunden ist.</summary>
    private async Task<bool> AddSourceArgsAsync(List<string> args)
    {
        var user = SelectedUser;
        switch (Kind)
        {
            case CaptureSourceKind.Local:
                if (user is not null && !user.Equals(Environment.UserName, StringComparison.OrdinalIgnoreCase)) { args.Add("--user"); args.Add(user); }
                return true;
            default:
                if (_connectedPath is null || user is null)
                {
                    await App.Window!.ShowMessageAsync(Localizer.T("ui-capture-title"), Localizer.T("ui-source-connect-first"));
                    return false;
                }
                args.Add(Kind == CaptureSourceKind.Vhdx ? "--vhdx" : "--remote");
                args.Add(_connectedPath);
                args.Add("--user"); args.Add(user);
                return true;
        }
    }

    /// <summary>Ausgabe: 0 = Ordner, 1 = Ordner + .pkprofile, 2 = nur .pkprofile.</summary>
    private void AddOutputArgs(List<string> args)
    {
        if (OutputBox.SelectedIndex == 1) args.Add("--zip");
        else if (OutputBox.SelectedIndex == 2) args.Add("--zip-only");
        if (SevenZipOption.IsOn(SevenZipBox)) args.Add("--7z");
    }

    private void SevenZip_Changed(object sender, RoutedEventArgs e) => SevenZipOption.Save(SevenZipBox);

    /// <summary>Gewählte Ausgabe für den nächsten Start merken.</summary>
    private void Output_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (OutputBox.SelectedIndex < 0) return;
        var settings = UiSettings.Load();
        if (settings.CaptureOutput != OutputBox.SelectedIndex) (settings with { CaptureOutput = OutputBox.SelectedIndex }).Save();
        SevenZipOption.Update(SevenZipBox, OutputBox);
    }

    /// <summary>Sammler: alle installierten Programme mit Regel + Windows + Inventar (SPEC 4.6).</summary>
    private async void Collect_Click(object sender, RoutedEventArgs e)
    {
        var folder = FolderBox.Text.Trim().TrimEnd('\\');
        var parent = Path.GetDirectoryName(folder);
        var leaf = Path.GetFileName(folder);
        if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(leaf)) { await App.Window!.ShowMessageAsync(Localizer.T("ui-capture-title"), Localizer.T("ui-no-folder")); return; }

        var args = new List<string> { "collect", "--out", parent, "--name", leaf };
        if (!await AddSourceArgsAsync(args)) return;
        AddOutputArgs(args);
        (UiSettings.Load() with { LastProfileFolder = parent }).Save();
        await App.Window!.RunCliAsync(args);
    }

    /// <summary>
    /// Gewählte Module als Backup-Job planen (Tools → Backup). Ein Backup sichert immer den angemeldeten Benutzer dieses
    /// PCs – die Aufgabe läuft unter seinem Konto.
    /// </summary>
    private async void Backup_Click(object sender, RoutedEventArgs e)
    {
        var title = Localizer.T("ui-capture-backup");
        var selected = _modules.Where(m => m.IsSelected).Select(m => m.Id).ToList();
        if (selected.Count == 0) { await App.Window!.ShowMessageAsync(title, Localizer.T("ui-no-selection")); return; }
        if (Kind != CaptureSourceKind.Local || (SelectedUser is { } user && !user.Equals(Environment.UserName, StringComparison.OrdinalIgnoreCase)))
        {
            await App.Window!.ShowMessageAsync(title, Localizer.T("ui-capture-backup-local-only", Environment.UserName));
            return;
        }

        var folder = FolderBox.Text.Trim().TrimEnd('\\');
        var parent = Path.GetDirectoryName(folder);
        var target = Path.Combine(string.IsNullOrEmpty(parent) ? DefaultProfileRoot() : parent, "Backup");
        var name = string.IsNullOrWhiteSpace(NameBox.Text) ? Environment.UserName : NameBox.Text.Trim();
        var format = OutputBox.SelectedIndex == 0 ? BackupFormat.Folder
            : SevenZipOption.IsOn(SevenZipBox) ? BackupFormat.SevenZip : BackupFormat.Archive;
        BackupDraft.Pending = new BackupDraft(selected, name, target, format);
        BackupDraft.IsNew = true;
        App.Window!.NavigateTo("backup");
    }

    private static string DefaultProfileRoot() =>
        UiSettings.Load().LastProfileFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Win-ProfileKit");

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        var selected = _modules.Where(m => m.IsSelected).Select(m => m.Id).ToList();
        if (selected.Count == 0) { await App.Window!.ShowMessageAsync(Localizer.T("ui-capture-title"), Localizer.T("ui-no-selection")); return; }
        if (string.IsNullOrWhiteSpace(FolderBox.Text)) { await App.Window!.ShowMessageAsync(Localizer.T("ui-capture-title"), Localizer.T("ui-no-folder")); return; }

        var args = new List<string> { "capture", "--out", FolderBox.Text.Trim(), "--name", string.IsNullOrWhiteSpace(NameBox.Text) ? "Profil" : NameBox.Text.Trim(), "--modules", string.Join(',', selected) };
        if (!await AddSourceArgsAsync(args)) return;
        AddOutputArgs(args);

        var parent = Path.GetDirectoryName(FolderBox.Text.Trim());
        if (!string.IsNullOrEmpty(parent)) (UiSettings.Load() with { LastProfileFolder = parent }).Save();
        await App.Window!.RunCliAsync(args);
    }
}
