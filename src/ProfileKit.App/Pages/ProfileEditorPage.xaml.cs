using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using ProfileKit.App.Services;
using ProfileKit.Core.Model;
using ProfileKit.Core.Packaging;
using ProfileKit.Core.Text;
using ProfileKit.Windows;

namespace ProfileKit.App.Pages;

/// <summary>
/// Tools → Profil-Editor (SPEC 4.13): gespeicherte Profile eines Ordners anzeigen, aufklappen und einzelne Einträge
/// (Module) löschen oder neu erfassen – auch das ganze Profil. Ausgeführt wird über <c>profilekit profile delete|update</c>,
/// jeweils nach einer Rückfrage, die Profil, Einträge und Quelle nennt.
/// </summary>
public sealed partial class ProfileEditorPage : Page
{
    private const int MaxListed = 12;

    private readonly ObservableCollection<ProfileEditorItem> _items = [];
    private IReadOnlyList<SourceUser> _localUsers = [];
    private bool _initialized;
    private bool _bulk;

    public ProfileEditorPage()
    {
        InitializeComponent();
        ProfileList.ItemsSource = _items;
        Loaded += async (_, _) =>
        {
            if (_initialized) return;
            _initialized = true;
            FolderBox.Text = UiSettings.Load().LastProfileFolder
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Win-ProfileKit");
            _localUsers = LoadLocalUsers();
            await ReloadAsync();
        };
    }

    private static bool IsThisPc(SourceInfo source) => source.Machine.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Benutzer dieses PCs; ohne Zugriff auf die Profilliste wenigstens der angemeldete.</summary>
    private static IReadOnlyList<SourceUser> LoadLocalUsers()
    {
        var current = UserProfiles.CurrentContext();
        try
        {
            var users = UserProfiles.List()
                .Select(p => new SourceUser(p.UserName, p.ProfilePath,
                    string.Equals(p.Sid, current.Sid, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (users.Count > 0) return users;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { }
        return [new SourceUser(current.UserName, current.ProfilePath, true)];
    }

    // ---------------------------------------------------------------- Laden

    private async Task ReloadAsync()
    {
        var folder = FolderBox.Text.Trim();
        var expanded = _items.Where(i => i.IsExpanded).Select(i => i.Location.Primary).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sources = _items.ToDictionary(i => i.Location.Primary, i => i.Source, StringComparer.OrdinalIgnoreCase);
        foreach (var item in _items) Detach(item);
        _items.Clear();
        ErrorBar.IsOpen = false;
        CountText.Text = string.Empty;

        if (folder.Length == 0 || !Directory.Exists(folder))
        {
            EmptyHint.Text = Localizer.T(folder.Length == 0 ? "ui-profiles-no-folder" : "ui-profiles-folder-missing", folder);
            EmptyHint.Visibility = Visibility.Visible;
            return;
        }

        EmptyHint.Text = Localizer.T("ui-profiles-loading");
        EmptyHint.Visibility = Visibility.Visible;
        var (loaded, errors) = await Task.Run(() =>
        {
            var ok = new List<(ProfileLocation Location, ProfileManifest Manifest)>();
            var failed = new List<string>();
            foreach (var location in ProfileLibrary.Scan(folder))
            {
                try { ok.Add((location, ProfilePackage.PeekManifest(location.Primary))); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                               or System.Text.Json.JsonException or InvalidOperationException)
                {
                    failed.Add($"{location.Label}: {ex.Message}");
                }
            }
            return (ok, failed);
        });

        // Ordner inzwischen gewechselt: Ergebnis verwerfen
        if (!string.Equals(folder, FolderBox.Text.Trim(), StringComparison.OrdinalIgnoreCase)) return;

        foreach (var (location, manifest) in loaded)
        {
            var item = CreateItem(location, manifest, sources.GetValueOrDefault(location.Primary));
            item.IsExpanded = expanded.Contains(location.Primary);
            _items.Add(item);
        }
        CountText.Text = Localizer.T("ui-profiles-count", _items.Count, folder);
        EmptyHint.Text = Localizer.T("ui-profiles-empty");
        EmptyHint.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (errors.Count > 0)
        {
            ErrorBar.Title = Localizer.T("ui-profiles-load-errors", errors.Count);
            ErrorBar.Message = string.Join("\n", errors.Take(5)) + (errors.Count > 5 ? "\n…" : "");
            ErrorBar.IsOpen = true;
        }
    }

    private ProfileEditorItem CreateItem(ProfileLocation location, ProfileManifest manifest, SourceUser? previous)
    {
        var source = manifest.Source;
        var subtitle = Localizer.T("ui-profiles-item", source.UserName, source.Machine, manifest.Modules.Count,
            manifest.CreatedUtc.LocalDateTime.ToString("g"));
        if (manifest.UpdatedUtc is { } updated) subtitle += " · " + Localizer.T("ui-profiles-updated", updated.LocalDateTime.ToString("g"));
        subtitle += "\n" + StorageText(location);

        // „Wie im Profil erfasst“ nur, wenn alle Einträge von Benutzern dieses PCs stammen
        var users = new List<SourceUser>();
        var labels = new List<string>();
        var recorded = RecordedSources(manifest);
        if (recorded.All(IsThisPc))
        {
            users.Add(new SourceUser(null, string.Empty, false));
            labels.Add(Localizer.T("ui-profiles-source-recorded", string.Join(", ", recorded.Select(s => s.UserName))));
        }
        foreach (var user in _localUsers)
        {
            users.Add(user);
            labels.Add(user.IsCurrent ? Localizer.T("ui-current-user", user.UserName!) : user.UserName!);
        }

        var item = new ProfileEditorItem
        {
            Location = location,
            Manifest = manifest,
            Title = $"{manifest.Name}  ·  {location.Label}",
            Subtitle = subtitle,
            Users = users,
            UserLabels = labels,
        };
        foreach (var m in manifest.Modules)
        {
            var details = $"{m.Id} · {m.FileCount} / {m.RegistryValueCount}";
            if (m.Source is { } own) details += $" · {own.UserName}@{own.Machine}";
            if (m.ContainsKeyfiles) details += " · Keyfile";
            if (m.RedactedEntries > 0) details += " · " + Localizer.T("ui-redacted", m.RedactedEntries);
            var entry = new SelectableItem { Id = m.Id, Title = m.DisplayName, Subtitle = details };
            entry.PropertyChanged += Entry_Changed;
            item.Modules.Add(entry);
        }

        // Quelle: vorige Wahl behalten, sonst „wie im Profil erfasst“; stammt das Profil von woanders, bleibt sie leer
        var index = previous is null ? -1 : users.FindIndex(u => u == previous);
        item.SourceIndex = index >= 0 ? index : users.Count > 0 && users[0].IsRecorded ? 0 : -1;
        item.PropertyChanged += Item_Changed;
        UpdateSelectionText(item);
        UpdateSourceHint(item);
        return item;
    }

    private void Detach(ProfileEditorItem item)
    {
        item.PropertyChanged -= Item_Changed;
        foreach (var m in item.Modules) m.PropertyChanged -= Entry_Changed;
    }

    /// <summary>Verschiedene Quellen der Einträge (Profilquelle und eigene Quellen zusammengeführter Module).</summary>
    private static List<SourceInfo> RecordedSources(ProfileManifest manifest)
    {
        var result = new List<SourceInfo>();
        foreach (var source in manifest.Modules.Select(manifest.SourceOf).Prepend(manifest.Source))
            if (!result.Any(s => s.SameAs(source))) result.Add(source);
        return result;
    }

    private static string StorageText(ProfileLocation location) =>
        location switch
        {
            { Folder: { } f, Archive: { } a } => Localizer.T("ui-profiles-storage-both", f, Path.GetFileName(a)),
            { Folder: { } f } => Localizer.T("ui-profiles-storage-folder", f),
            _ => Localizer.T("ui-profiles-storage-archive", location.Archive!),
        };

    // ------------------------------------------------------ Auswahl und Quelle

    private void Entry_Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (_bulk || e.PropertyName != nameof(SelectableItem.IsSelected) || sender is not SelectableItem entry) return;
        var item = _items.FirstOrDefault(i => i.Modules.Contains(entry));
        if (item is not null) UpdateSelectionText(item);
    }

    private void Item_Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is ProfileEditorItem item && e.PropertyName == nameof(ProfileEditorItem.SourceIndex)) UpdateSourceHint(item);
    }

    private static void UpdateSelectionText(ProfileEditorItem item) =>
        item.SelectionText = Localizer.T("ui-profiles-selected", item.Modules.Count(m => m.IsSelected), item.Modules.Count);

    /// <summary>Zeigt die Quelle laut Profil und warnt, wenn die gewählte davon abweicht oder Adminrechte braucht.</summary>
    private void UpdateSourceHint(ProfileEditorItem item)
    {
        var recorded = RecordedSources(item.Manifest);
        var lines = new List<string> { Localizer.T("ui-profiles-source-profile", string.Join(", ", recorded.Select(s => $"{s.UserName}@{s.Machine}"))) };
        var chosen = item.Source;
        if (chosen is null)
            lines.Add(Localizer.T(recorded.All(IsThisPc) ? "ui-profiles-source-none" : "ui-profiles-source-foreign"));
        else if (!chosen.IsRecorded && !recorded.All(s => IsThisPc(s) && s.UserName.Equals(chosen.UserName, StringComparison.OrdinalIgnoreCase)))
            lines.Add(Localizer.T("ui-profiles-source-differs"));
        if (chosen is not null && NeedsAdmin(item, chosen)) lines.Add(Localizer.T("ui-profiles-source-admin"));
        item.SourceHint = string.Join("\n", lines);
    }

    /// <summary>Andere Benutzer als der angemeldete werden über ihren Offline-Hive gelesen – das braucht Adminrechte.</summary>
    private bool NeedsAdmin(ProfileEditorItem item, SourceUser chosen) =>
        !App.Window!.IsAdmin && (chosen.IsRecorded
            ? RecordedSources(item.Manifest).Any(s => !_localUsers.Any(u => u.IsCurrent && u.UserName!.Equals(s.UserName, StringComparison.OrdinalIgnoreCase)))
            : !chosen.IsCurrent);

    private void SelectAll_Click(object sender, RoutedEventArgs e) => SetAll(sender, true);
    private void SelectNone_Click(object sender, RoutedEventArgs e) => SetAll(sender, false);

    private void SetAll(object sender, bool selected)
    {
        if ((sender as FrameworkElement)?.Tag is not ProfileEditorItem item) return;
        _bulk = true;
        try { foreach (var m in item.Modules) m.IsSelected = selected; }
        finally { _bulk = false; }
        UpdateSelectionText(item);
    }

    // ---------------------------------------------------------- Ordner

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (await Pickers.PickFolderAsync(App.Window!) is not { } folder) return;
        FolderBox.Text = folder;
        (UiSettings.Load() with { LastProfileFolder = folder }).Save();
        await ReloadAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ReloadAsync();

    private async void FolderBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != global::Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        await ReloadAsync();
    }

    // ------------------------------------------------------ Löschen, Update

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ProfileEditorItem item) return;
        var title = Localizer.T("ui-profiles-delete-title");
        var selected = item.Selected;
        if (selected.Count == 0) { await App.Window!.ShowMessageAsync(title, Localizer.T("ui-no-selection")); return; }
        if (selected.Count == item.Modules.Count) { await App.Window!.ShowMessageAsync(title, Localizer.T("profile-delete-all", item.Manifest.Name)); return; }

        var message = Localizer.T("ui-profiles-delete-confirm", selected.Count, item.Manifest.Name, LocationText(item.Location), EntryList(selected));
        if (!await App.Window!.ConfirmAsync(title, message, Localizer.T("ui-profiles-delete-ok"))) return;
        await RunAsync(["profile", "delete", "--profile", item.Location.Primary, "--modules", string.Join(',', selected.Select(m => m.Id))]);
    }

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ProfileEditorItem item) return;
        var selected = item.Selected;
        if (selected.Count == 0) { await App.Window!.ShowMessageAsync(Localizer.T("ui-profiles-update-title"), Localizer.T("ui-no-selection")); return; }
        await UpdateAsync(item, selected);
    }

    /// <summary>Profilebene: alle Einträge neu erfassen.</summary>
    private async void UpdateAll_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ProfileEditorItem item) await UpdateAsync(item, null);
    }

    /// <param name="selected">Einträge; null = das ganze Profil.</param>
    private async Task UpdateAsync(ProfileEditorItem item, IReadOnlyList<SelectableItem>? selected)
    {
        var title = Localizer.T("ui-profiles-update-title");
        if (item.Source is not { } chosen)
        {
            item.IsExpanded = true;   // Quellauswahl sichtbar machen
            await App.Window!.ShowMessageAsync(title, Localizer.T("ui-profiles-source-required", item.Manifest.Name));
            return;
        }

        var entries = selected is null ? Localizer.T("ui-profiles-all-entries", item.Modules.Count) : EntryList(selected);
        var message = Localizer.T("ui-profiles-update-confirm", item.Manifest.Name, LocationText(item.Location), entries, SourceText(item, chosen));
        if (NeedsAdmin(item, chosen)) message += "\n\n" + Localizer.T("ui-profiles-source-admin");
        if (!await App.Window!.ConfirmAsync(title, message, Localizer.T("ui-profiles-update-ok"))) return;

        var args = new List<string> { "profile", "update", "--profile", item.Location.Primary };
        if (selected is not null) args.AddRange(new[] { "--modules", string.Join(',', selected.Select(m => m.Id)) });
        if (!chosen.IsRecorded) args.AddRange(new[] { "--user", chosen.UserName! });
        await RunAsync(args);
    }

    private async Task RunAsync(List<string> args)
    {
        if (await App.Window!.RunCliAsync(args) is null) return;   // es lief schon etwas
        await ReloadAsync();
    }

    // ------------------------------------------------------------- Texte

    private static string LocationText(ProfileLocation location) => location switch
    {
        { Folder: { } f, Archive: { } a } => f + "\n" + Localizer.T("ui-profiles-archive-rewritten", a),
        { Folder: { } f } => f,
        _ => location.Archive + "\n" + Localizer.T("ui-profiles-archive-repacked"),
    };

    private static string EntryList(IReadOnlyList<SelectableItem> entries) =>
        string.Join("\n", entries.Take(MaxListed).Select(m => $"• {m.Title} ({m.Id})"))
        + (entries.Count > MaxListed ? "\n" + Localizer.T("ui-profiles-more", entries.Count - MaxListed) : "");

    /// <summary>Quelle für die Rückfrage: Benutzer, Profilpfad und ob sie von der Quelle im Profil abweicht.</summary>
    private static string SourceText(ProfileEditorItem item, SourceUser chosen)
    {
        var recorded = RecordedSources(item.Manifest);
        if (chosen.IsRecorded)
            return Localizer.T("ui-profiles-source-recorded-text",
                string.Join(", ", recorded.Select(s => $"{s.UserName}@{s.Machine} ({s.ProfilePath})")));
        var text = Localizer.T("ui-profiles-source-user-text", chosen.UserName!, Environment.MachineName, chosen.ProfilePath);
        if (!recorded.All(s => IsThisPc(s) && s.UserName.Equals(chosen.UserName, StringComparison.OrdinalIgnoreCase)))
            text += "\n" + Localizer.T("ui-profiles-source-differs-text", string.Join(", ", recorded.Select(s => $"{s.UserName}@{s.Machine}")));
        return text;
    }
}
