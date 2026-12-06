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
    private bool _bulk;

    public ToolsPage()
    {
        InitializeComponent();
        InputList.ItemsSource = _inputs;
        _inputs.CollectionChanged += (_, _) => Refresh();
        OutputBox.ItemsSource = new[] { Localizer.T("ui-output-folder"), Localizer.T("ui-output-both"), Localizer.T("ui-output-zip") };
        OutputBox.SelectedIndex = Math.Clamp(UiSettings.Load().CaptureOutput, 0, 2);
        SevenZipOption.Init(SevenZipBox, OutputBox);
        if (UiSettings.Load().LastProfileFolder is { } last) FolderBox.Text = Path.Combine(last, "Merged");
        NameBox.Text = "Merged";
        Refresh();
    }

    private void Output_Changed(object sender, SelectionChangedEventArgs e) => SevenZipOption.Update(SevenZipBox, OutputBox);

    private void SevenZip_Changed(object sender, RoutedEventArgs e) => SevenZipOption.Save(SevenZipBox);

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
        var label = Path.GetFileName(path.TrimEnd('\\', '/'));
        var item = new MergeInputItem { Path = path, Label = label, Title = $"{manifest.Name}  ·  {label}" };
        foreach (var m in manifest.Modules)
        {
            var module = new SelectableItem { Id = m.Id, Title = m.DisplayName, Subtitle = $"{m.Id} · {m.FileCount} / {m.RegistryValueCount}", IsSelected = true };
            module.PropertyChanged += Module_Changed;
            item.Modules.Add(module);
        }
        _inputs.Add(item);
        if (_inputs.Count == 1 && string.IsNullOrWhiteSpace(FolderBox.Text))
            FolderBox.Text = Path.Combine(Path.GetDirectoryName(path.TrimEnd('\\', '/')) ?? string.Empty, "Merged");
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (InputList.SelectedItem is MergeInputItem item)
        {
            foreach (var m in item.Modules) m.PropertyChanged -= Module_Changed;
            _inputs.Remove(item);
            _manifests.Remove(item.Path);
        }
    }

    private void ModulesAll_Click(object sender, RoutedEventArgs e) => SetAll(sender, true);
    private void ModulesNone_Click(object sender, RoutedEventArgs e) => SetAll(sender, false);

    /// <summary>Alle Module eines Profils an- oder abwählen; die Vorschau wird danach einmal aktualisiert.</summary>
    private void SetAll(object sender, bool selected)
    {
        if ((sender as FrameworkElement)?.Tag is not MergeInputItem item) return;
        _bulk = true;
        try { foreach (var m in item.Modules) m.IsSelected = selected; }
        finally { _bulk = false; }
        Refresh();
    }

    private void Module_Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (!_bulk && e.PropertyName == nameof(SelectableItem.IsSelected)) Refresh();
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

    /// <summary>
    /// Vorschau, wie <c>merge</c> sie plant: wie viele Module das Ergebnis hat, welche mehrfach vorkommen und welche
    /// überall abgewählt sind. Gewählte Module, die ein anderes Profil ersetzt, werden in der Modulliste markiert.
    /// </summary>
    private void Refresh()
    {
        EmptyHint.Visibility = _inputs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateButtons();
        foreach (var input in _inputs) input.Subtitle = SubtitleOf(input);
        if (_inputs.Count == 0) { SummaryText.Text = string.Empty; MergeButton.IsEnabled = false; return; }

        var plan = ProfileMerger.Plan(_inputs.Select(i => _manifests[i.Path]).ToList(), PreferFirstBox.IsChecked == true, CurrentSkip());
        var winners = plan.Items.ToDictionary(i => i.ModuleId, i => i.Winner, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < _inputs.Count; i++)
        {
            foreach (var m in _inputs[i].Modules)
                m.Status = m.IsSelected && winners.TryGetValue(m.Id, out var w) && w != i
                    ? Localizer.T("ui-tools-merge-replaced", _inputs[w].Label)
                    : string.Empty;
        }

        var duplicates = plan.Items.Where(i => i.Dropped.Count > 0).Select(i => i.ModuleId).ToList();
        var text = Localizer.T("ui-tools-merge-summary", plan.Items.Count, duplicates.Count);
        if (duplicates.Count > 0)
            text += " " + Localizer.T(PreferFirstBox.IsChecked == true ? "ui-tools-merge-dup-first" : "ui-tools-merge-dup-last", string.Join(", ", duplicates));
        if (plan.Omitted.Count > 0)
            text += " " + Localizer.T("ui-tools-merge-omitted", string.Join(", ", plan.Omitted));
        SummaryText.Text = text;
        MergeButton.IsEnabled = _inputs.Count >= 2 && plan.Items.Count > 0;
    }

    private string SubtitleOf(MergeInputItem input)
    {
        var manifest = _manifests[input.Path];
        var text = Localizer.T("ui-tools-merge-item", manifest.Source.UserName, manifest.Source.Machine, manifest.Modules.Count,
            manifest.CreatedUtc.ToLocalTime().ToString("d"));
        var selected = input.Modules.Count(m => m.IsSelected);
        return selected == input.Modules.Count ? text : text + " · " + Localizer.T("ui-tools-merge-selected", selected, input.Modules.Count);
    }

    /// <summary>Abgewählte Module je Eingang (Index ab 0), so wie <c>merge --skip</c> sie erwartet.</summary>
    private List<(int Input, string ModuleId)> Deselected() =>
        _inputs.SelectMany((input, i) => input.Modules.Where(m => !m.IsSelected).Select(m => (i, m.Id))).ToList();

    private MergeSkip CurrentSkip() => MergeSkip.Parse(MergeSkip.Format(Deselected()), _inputs.Count);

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
        args.AddRange(new[] { "--out", folder });
        if (!string.IsNullOrWhiteSpace(NameBox.Text)) args.AddRange(new[] { "--name", NameBox.Text.Trim() });
        if (PreferFirstBox.IsChecked == true) args.Add("--prefer-first");
        var skip = MergeSkip.Format(Deselected());
        if (skip.Length > 0) args.AddRange(new[] { "--skip", skip });
        if (OutputBox.SelectedIndex == 1) args.Add("--zip");
        else if (OutputBox.SelectedIndex == 2) args.Add("--zip-only");
        if (SevenZipOption.IsOn(SevenZipBox)) args.Add("--7z");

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
