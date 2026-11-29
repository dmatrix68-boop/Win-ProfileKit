using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ProfileKit.App.Services;
using ProfileKit.Core.Model;
using ProfileKit.Core.Packaging;
using ProfileKit.Core.Text;

namespace ProfileKit.App.Pages;

/// <summary>Werkzeuge rund um Profile. Erstes Werkzeug: mehrere Profile zu einem zusammenführen.</summary>
public sealed partial class ToolsPage : Page
{
    private readonly ObservableCollection<MergeInputItem> _inputs = [];
    private readonly Dictionary<string, ProfileManifest> _manifests = new(StringComparer.OrdinalIgnoreCase);

    public ToolsPage()
    {
        InitializeComponent();
        InputList.ItemsSource = _inputs;
        _inputs.CollectionChanged += (_, _) => Refresh();
        OutputBox.ItemsSource = new[] { Localizer.T("ui-output-folder"), Localizer.T("ui-output-both"), Localizer.T("ui-output-zip") };
        OutputBox.SelectedIndex = Math.Clamp(UiSettings.Load().CaptureOutput, 0, 2);
        if (UiSettings.Load().LastProfileFolder is { } last) FolderBox.Text = Path.Combine(last, "Merged");
        NameBox.Text = "Merged";
        Refresh();
    }

    private async void AddFiles_Click(object sender, RoutedEventArgs e)
    {
        foreach (var file in await Pickers.PickFilesAsync(App.Window!, ProfilePackage.ArchiveExtension)) await AddAsync(file);
    }

    private async void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        if (await Pickers.PickFolderAsync(App.Window!) is { } folder) await AddAsync(folder);
    }

    /// <summary>Profil aufnehmen; profile.json wird gelesen, ohne ein Archiv zu entpacken.</summary>
    private async Task AddAsync(string path)
    {
        if (_inputs.Any(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase))) return;
        ProfileManifest manifest;
        try
        {
            manifest = await Task.Run(() => ProfilePackage.PeekManifest(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            await App.Window!.ShowMessageAsync(Localizer.T("ui-tools-merge-title"), Localizer.T("ui-tools-merge-invalid", path, ex.Message));
            return;
        }
        _manifests[path] = manifest;
        _inputs.Add(new MergeInputItem
        {
            Path = path,
            Title = $"{manifest.Name}  ·  {Path.GetFileName(path.TrimEnd('\\', '/'))}",
            Subtitle = Localizer.T("ui-tools-merge-item", manifest.Source.UserName, manifest.Source.Machine, manifest.Modules.Count,
                manifest.CreatedUtc.ToLocalTime().ToString("d")),
        });
        if (_inputs.Count == 1 && string.IsNullOrWhiteSpace(FolderBox.Text))
            FolderBox.Text = Path.Combine(Path.GetDirectoryName(path.TrimEnd('\\', '/')) ?? string.Empty, "Merged");
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (InputList.SelectedItem is MergeInputItem item) { _inputs.Remove(item); _manifests.Remove(item.Path); }
    }

    private void Up_Click(object sender, RoutedEventArgs e) => Move(-1);
    private void Down_Click(object sender, RoutedEventArgs e) => Move(1);

    private void Move(int delta)
    {
        var index = InputList.SelectedIndex;
        var target = index + delta;
        if (index < 0 || target < 0 || target >= _inputs.Count) return;
        _inputs.Move(index, target);
        InputList.SelectedIndex = target;
    }

    private void Input_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();
    private void Prefer_Changed(object sender, RoutedEventArgs e) => Refresh();

    private void UpdateButtons()
    {
        var index = InputList.SelectedIndex;
        RemoveButton.IsEnabled = index >= 0;
        UpButton.IsEnabled = index > 0;
        DownButton.IsEnabled = index >= 0 && index < _inputs.Count - 1;
    }

    /// <summary>Vorschau: wie viele Module das Ergebnis hat und welche mehrfach vorkommen.</summary>
    private void Refresh()
    {
        EmptyHint.Visibility = _inputs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        MergeButton.IsEnabled = _inputs.Count >= 2;
        UpdateButtons();
        if (_inputs.Count == 0) { SummaryText.Text = string.Empty; return; }

        var ids = _inputs.Where(i => _manifests.ContainsKey(i.Path))
            .SelectMany(i => _manifests[i.Path].Modules.Select(m => m.Id))
            .GroupBy(id => id, StringComparer.OrdinalIgnoreCase).ToList();
        var duplicates = ids.Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        var text = Localizer.T("ui-tools-merge-summary", ids.Count, duplicates.Count);
        if (duplicates.Count > 0)
            text += " " + Localizer.T(PreferFirstBox.IsChecked == true ? "ui-tools-merge-dup-first" : "ui-tools-merge-dup-last", string.Join(", ", duplicates));
        SummaryText.Text = text;
    }

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (await Pickers.PickFolderAsync(App.Window!) is { } folder) FolderBox.Text = Path.Combine(folder, string.IsNullOrWhiteSpace(NameBox.Text) ? "Merged" : NameBox.Text.Trim());
    }

    private async void Merge_Click(object sender, RoutedEventArgs e)
    {
        var title = Localizer.T("ui-tools-merge-title");
        var folder = FolderBox.Text.Trim();
        if (folder.Length == 0) { await App.Window!.ShowMessageAsync(title, Localizer.T("ui-tools-merge-need-folder")); return; }
        if (_inputs.Any(i => string.Equals(Path.GetFullPath(i.Path).TrimEnd('\\'), Path.GetFullPath(folder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
        {
            await App.Window!.ShowMessageAsync(title, Localizer.T("ui-tools-merge-target-is-input"));
            return;
        }

        var args = new List<string> { "merge" };
        args.AddRange(_inputs.Select(i => i.Path));
        args.AddRange(["--out", folder]);
        if (!string.IsNullOrWhiteSpace(NameBox.Text)) args.AddRange(["--name", NameBox.Text.Trim()]);
        if (PreferFirstBox.IsChecked == true) args.Add("--prefer-first");
        if (OutputBox.SelectedIndex == 1) args.Add("--zip");
        else if (OutputBox.SelectedIndex == 2) args.Add("--zip-only");

        // Vorhandenes Ziel nur nach Rückfrage überschreiben
        var archive = folder.TrimEnd('\\') + ProfilePackage.ArchiveExtension;
        var exists = OutputBox.SelectedIndex == 2 ? File.Exists(archive)
            : Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any();
        if (exists)
        {
            if (!await App.Window!.ConfirmAsync(title, Localizer.T("ui-tools-merge-overwrite", OutputBox.SelectedIndex == 2 ? archive : folder), Localizer.T("ui-overwrite")))
                return;
            args.Add("--force");
        }

        var exit = await App.Window!.RunCliAsync(args);
        if (exit == 0 && Path.GetDirectoryName(folder) is { Length: > 0 } parent) (UiSettings.Load() with { LastProfileFolder = parent }).Save();
    }
}
