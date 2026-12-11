using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using ProfileKit.Core.Model;
using ProfileKit.Core.Packaging;

namespace ProfileKit.App.Services;

/// <summary>
/// Mögliche Quelle für ein Update im Profil-Editor: ein Benutzer dieses PCs oder – <see cref="UserName"/> null – die
/// Benutzer, von denen die Einträge laut Profil erfasst wurden (nur, wenn alle von diesem PC stammen).
/// </summary>
public sealed record SourceUser(string? UserName, string ProfilePath, bool IsCurrent)
{
    public bool IsRecorded => UserName is null;
}

/// <summary>
/// Ein gespeichertes Profil auf der Seite „Tools → Profil-Editor“: aufklappbar, mit seinen Modulen (Einträgen) zum
/// Ankreuzen und dem Benutzer, von dem ein Update erfasst wird.
/// </summary>
public sealed class ProfileEditorItem : INotifyPropertyChanged
{
    private bool _isExpanded;
    private int _sourceIndex = -1;
    private string _selectionText = string.Empty;
    private string _sourceHint = string.Empty;

    public required ProfileLocation Location { get; init; }
    public required ProfileManifest Manifest { get; init; }
    public required string Title { get; init; }
    public required string Subtitle { get; init; }

    /// <summary>Module des Profils; <see cref="SelectableItem.Id"/> ist die Modul-ID. Nichts ist vorausgewählt.</summary>
    public ObservableCollection<SelectableItem> Modules { get; } = [];

    /// <summary>Mögliche Quellen: ggf. „wie im Profil erfasst“, dann die Benutzer dieses PCs.</summary>
    public required IReadOnlyList<SourceUser> Users { get; init; }

    /// <summary>Anzeige der Benutzer in der Auswahl.</summary>
    public required IReadOnlyList<string> UserLabels { get; init; }

    public bool IsExpanded
    {
        get => _isExpanded;
        set { if (_isExpanded != value) { _isExpanded = value; OnChanged(); } }
    }

    /// <summary>Gewählte Quelle (Index in <see cref="Users"/>); -1 = noch keine gewählt.</summary>
    public int SourceIndex
    {
        get => _sourceIndex;
        set { if (_sourceIndex != value) { _sourceIndex = value; OnChanged(); OnChanged(nameof(Source)); } }
    }

    public SourceUser? Source => _sourceIndex >= 0 && _sourceIndex < Users.Count ? Users[_sourceIndex] : null;

    /// <summary>„3 von 12 ausgewählt“.</summary>
    public string SelectionText
    {
        get => _selectionText;
        set { if (_selectionText != value) { _selectionText = value; OnChanged(); } }
    }

    /// <summary>Quelle laut Profil und Hinweise zur gewählten Quelle (anderer Rechner, abweichend, Adminrechte).</summary>
    public string SourceHint
    {
        get => _sourceHint;
        set { if (_sourceHint != value) { _sourceHint = value; OnChanged(); } }
    }

    public IReadOnlyList<SelectableItem> Selected => Modules.Where(m => m.IsSelected).ToList();

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
