using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ProfileKit.App.Services;
using ProfileKit.Core.Agent;
using ProfileKit.Core.Text;

namespace ProfileKit.App.Pages;

/// <summary>
/// Tools → Regel-Editor: alle geladenen Regeln (Katalog und eigene) zum Bearbeiten im externen Editor oder Löschen
/// (opt-in, Papierkorb über <c>profilekit catalog delete</c>), dazu die Liste der dauerhaft ignorierten Programme.
/// </summary>
public sealed partial class RulesPage : Page
{
    private readonly List<SelectableItem> _all = [];
    private readonly ObservableCollection<SelectableItem> _shown = [];
    private readonly ObservableCollection<SelectableItem> _ignored = [];

    public RulesPage()
    {
        InitializeComponent();
        RuleList.ItemsSource = _shown;
        IgnoredList.ItemsSource = _ignored;
        Loaded += (_, _) => Reload();
    }

    // ---------------------------------------------------------------- Laden

    private void Reload()
    {
        var selected = _all.Where(i => i.IsSelected).Select(i => i.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in _all) item.PropertyChanged -= Item_Changed;
        _all.Clear();

        var catalog = Data.LoadCatalog();
        foreach (var rule in catalog.Rules.OrderBy(r => r.DisplayName, StringComparer.CurrentCultureIgnoreCase))
        {
            var file = catalog.FileOf(rule.Id) ?? string.Empty;
            var own = IsBelow(file, Data.UserRulesDirectory);
            var relative = Path.GetRelativePath(own ? Data.UserRulesDirectory : Data.CatalogDirectory, file);
            var item = new SelectableItem
            {
                Id = rule.Id,
                Title = $"{rule.DisplayName} ({rule.Id})",
                Subtitle = $"{rule.WingetId ?? "–"} · {Localizer.T(own ? "ui-rules-origin-user" : "ui-rules-origin-catalog")} · {relative}",
                Tag = file,
                IsSelected = selected.Contains(rule.Id),
            };
            item.PropertyChanged += Item_Changed;
            _all.Add(item);
        }

        ErrorBar.IsOpen = catalog.LoadErrors.Count > 0;
        ErrorBar.Title = Localizer.T("ui-rules-load-errors", catalog.LoadErrors.Count);
        ErrorBar.Message = string.Join("\n", catalog.LoadErrors.Take(5)) + (catalog.LoadErrors.Count > 5 ? "\n…" : "");
        EditorText.Text = Localizer.T("ui-rules-editor", Path.GetFileName(ExternalEditor.Resolve(UiSettings.Load().Editor)));
        ApplyFilter();
        LoadIgnored();
    }

    private void LoadIgnored()
    {
        _ignored.Clear();
        foreach (var e in IgnoreList.Load(Data.IgnoreListPath))
            _ignored.Add(new SelectableItem { Id = e.Pattern, Title = e.Pattern, Subtitle = e.Reason ?? string.Empty });
        IgnoredText.Text = Localizer.T(_ignored.Count == 0 ? "ui-rules-ignored-empty" : "ui-rules-ignored-text", Data.IgnoreListPath);
        IgnoredList.Visibility = IgnoredActions.Visibility = _ignored.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static bool IsBelow(string file, string dir) =>
        file.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------- Filter und Auswahl

    private void ApplyFilter()
    {
        var words = FilterBox.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        _shown.Clear();
        foreach (var item in _all.Where(i => words.All(w => i.Title.Contains(w, StringComparison.CurrentCultureIgnoreCase)
                                                          || (i.Subtitle?.Contains(w, StringComparison.CurrentCultureIgnoreCase) ?? false))))
            _shown.Add(item);
        UpdateCount();
    }

    private void Filter_Changed(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void Item_Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SelectableItem.IsSelected)) UpdateCount();
    }

    private void UpdateCount() =>
        CountText.Text = Localizer.T("ui-rules-count", _all.Count(i => i.IsSelected), _shown.Count, _all.Count);

    /// <summary>Wählt nur die angezeigten (gefilterten) Regeln.</summary>
    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _shown) item.IsSelected = true;
    }

    private void SelectNone_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _all) item.IsSelected = false;
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => Reload();

    // ------------------------------------------------------ Bearbeiten, Löschen

    private List<SelectableItem> Selected() => _all.Where(i => i.IsSelected).ToList();

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        var files = Selected().Select(i => (string)i.Tag!).ToList();
        if (files.Count == 0) { await App.Window!.ShowMessageAsync(Localizer.T("ui-rules-edit"), Localizer.T("ui-no-selection")); return; }
        await OpenAsync(files);
    }

    private async void EditOne_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SelectableItem { Tag: string file }) await OpenAsync([file]);
    }

    private static async Task OpenAsync(List<string> files)
    {
        try
        {
            ExternalEditor.Open(files);
            App.Window!.AppendLog(Localizer.T("ui-rules-opened", files.Count, string.Join(", ", files.Select(Path.GetFileName))));
        }
        catch (Exception ex) when (ex is FileNotFoundException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            await App.Window!.ShowMessageAsync(Localizer.T("ui-rules-edit"), ex.Message);
        }
    }

    /// <summary>Löscht die angekreuzten Regeln nach Rückfrage – die Dateien gehen in den Papierkorb.</summary>
    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        var selected = Selected();
        if (selected.Count == 0) { await App.Window!.ShowMessageAsync(Localizer.T("ui-rules-delete-title"), Localizer.T("ui-no-selection")); return; }
        var names = string.Join("\n", selected.Take(12).Select(i => "• " + i.Title)) + (selected.Count > 12 ? "\n…" : "");
        if (!await App.Window!.ConfirmAsync(Localizer.T("ui-rules-delete-title"), Localizer.T("ui-rules-delete-confirm", selected.Count, names),
                                            Localizer.T("ui-rules-delete-ok")))
            return;
        await App.Window!.RunCliAsync(["catalog", "delete", string.Join(',', selected.Select(i => i.Id))]);
        foreach (var item in selected) item.IsSelected = false;
        Reload();
    }

    // ------------------------------------------------------ Ignorierte Programme

    private async void Unignore_Click(object sender, RoutedEventArgs e)
    {
        var selected = _ignored.Where(i => i.IsSelected).ToList();
        if (selected.Count == 0) { await App.Window!.ShowMessageAsync(Localizer.T("ui-rules-unignore"), Localizer.T("ui-no-selection")); return; }
        foreach (var item in selected)
            if (await App.Window!.RunCliAsync(["ai", "unignore", item.Id]) is null) break;
        LoadIgnored();
    }
}
