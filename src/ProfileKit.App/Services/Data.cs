using System.ComponentModel;
using System.Runtime.CompilerServices;
using ProfileKit.Core.Agent;
using ProfileKit.Core.Catalog;

namespace ProfileKit.App.Services;

/// <summary>Lesender Zugriff auf Katalog, Vorschläge und KI-Einstellungen – dieselben Orte wie die CLI.</summary>
public static class Data
{
    public static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static string UserRulesDirectory => Path.Combine(LocalAppData, "Win-ProfileKit", "rules");
    public static string AiSettingsPath => AiSettings.PathFor(LocalAppData);
    public static string IgnoreListPath => IgnoreList.PathFor(LocalAppData);
    public static string CatalogDirectory => Path.Combine(AppPaths.Home, "rules");

    public static RuleCatalog LoadCatalog() =>
        RuleCatalog.Load(CatalogDirectory, UserRulesDirectory);

    public static ProposalStore Proposals => new(ProposalStore.DefaultDirectory(LocalAppData));

    public static int UserRuleCount() =>
        Directory.Exists(UserRulesDirectory) ? Directory.GetFiles(UserRulesDirectory, "*.json").Length : 0;
}

/// <summary>Auswählbarer Eintrag (Modul, Vorschlag) für Listen mit Kontrollkästchen.</summary>
public sealed class SelectableItem : INotifyPropertyChanged
{
    private bool _isSelected;

    public required string Id { get; init; }
    public required string Title { get; init; }
    public string? Subtitle { get; init; }

    /// <summary>false = nur Anzeige (z. B. Programm mit vorhandener Regel im Trockenlauf).</summary>
    public bool IsSelectable { get; init; } = true;

    /// <summary>Freie Zusatzdaten der Seite (z. B. die Entscheidung im Stapel-Plan).</summary>
    public object? Tag { get; init; }

    private string _status = string.Empty;

    public bool IsSelected
    {
        get => _isSelected;
        set { if (_isSelected != value) { _isSelected = value; OnChanged(); } }
    }

    /// <summary>Zusatzinfo, die sich ändern kann (z. B. „Einstellungen vorhanden“ je nach Quelle).</summary>
    public string Status
    {
        get => _status;
        set { if (_status != value) { _status = value; OnChanged(); } }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
/// Ein Eingangsprofil auf der Seite „Tools → Profile zusammenführen“, mit seinen Modulen zum Abwählen.
/// </summary>
public sealed class MergeInputItem : INotifyPropertyChanged
{
    private string _subtitle = string.Empty;
    private bool _isExpanded;

    public required string Path { get; init; }
    public required string Title { get; init; }

    /// <summary>Kennzeichnung in Meldungen und Vorschau (Datei- bzw. Ordnername).</summary>
    public required string Label { get; init; }

    /// <summary>Module des Profils; <see cref="SelectableItem.Id"/> ist die Modul-ID.</summary>
    public System.Collections.ObjectModel.ObservableCollection<SelectableItem> Modules { get; } = [];

    public string Subtitle
    {
        get => _subtitle;
        set { if (_subtitle != value) { _subtitle = value; OnChanged(); } }
    }

    /// <summary>Modulliste aufgeklappt.</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set { if (_isExpanded != value) { _isExpanded = value; OnChanged(); } }
    }

    /// <summary>Für x:Bind: Zeile nur zeigen, wenn sie Text hat.</summary>
    public static Microsoft.UI.Xaml.Visibility HasText(string? text) =>
        string.IsNullOrEmpty(text) ? Microsoft.UI.Xaml.Visibility.Collapsed : Microsoft.UI.Xaml.Visibility.Visible;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
