using System.Collections.ObjectModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using global::Windows.Graphics;
using Microsoft.UI.Xaml.Controls;
using ProfileKit.App.Pages;
using ProfileKit.App.Services;
using ProfileKit.Core.Text;

namespace ProfileKit.App;

public sealed partial class MainWindow : Window
{
    private readonly CliRunner _runner = new();
    /// <summary>Protokoll zeilenweise; die Anzeige (ItemsRepeater) erzeugt nur die sichtbaren Zeilen.</summary>
    private readonly ObservableCollection<string> _log = [];
    private const int MaxLogLines = 20_000, TrimToLines = 15_000;
    private bool _scrollPending;
    private RectInt32? _normalBounds;

    public MainWindow()
    {
        InitializeComponent();
        AppTheme.Apply(this, UiSettings.Load().Theme);
        RestorePlacement();
        var icon = Path.Combine(AppContext.BaseDirectory, "profilekit.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);
        AppWindow.Changed += AppWindow_Changed;
        Closed += (_, _) => SavePlacement();
        AdminBar.IsOpen = !Elevation.IsAdministrator();
        _runner.Line += (line, isError) => DispatcherQueue.TryEnqueue(() => OnCliLine(line, isError));
        _logHeight = Math.Max(MinLogHeight, UiSettings.Load().LogHeight ?? DefaultLogHeight);
        LogScroll.Height = _logHeight;
        LogLines.ItemsSource = _log;
        LogGrip.DragStarted += () => _dragStartHeight = LogScroll.ActualHeight;
        LogGrip.Dragging += dy => SetLogHeight(_dragStartHeight - dy);
        Nav.SelectedItem = Nav.MenuItems[0];
    }

    // ------------------------------------------------------ Protokollhöhe und Vollbild

    private const double DefaultLogHeight = 180, MinLogHeight = 80, MinPageHeight = 160;
    private double _logHeight;        // gewünschte Höhe (gespeichert); angezeigt wird höchstens, was Platz hat
    private double _dragStartHeight;

    private bool IsFullView => FullViewButton.IsChecked == true;

    /// <summary>Höhe aller Teile um den Protokolltext herum: Kopfzeile, Ränder, Griff.</summary>
    private double LogChrome => Math.Max(0, LogPanel.ActualHeight - LogScroll.ActualHeight)
                                + LogPanel.Margin.Top + LogPanel.Margin.Bottom;

    private double AvailableHeight => RootGrid.ActualHeight - (AdminBar.IsOpen ? AdminBar.ActualHeight : 0) - LogChrome;

    /// <summary>Neue Höhe vom Ziehgriff: begrenzt, damit oben immer noch etwas von der Seite sichtbar bleibt.</summary>
    private void SetLogHeight(double height)
    {
        _logHeight = Math.Max(MinLogHeight, Math.Min(height, AvailableHeight - MinPageHeight));
        LogScroll.Height = _logHeight;
    }

    /// <summary>Passt die Höhe an die Fenstergröße an: im Vollbild ganz ausfüllen, sonst die gewünschte Höhe, soweit Platz ist.</summary>
    private void FitLog()
    {
        if (!LogExpander.IsExpanded || RootGrid.ActualHeight <= 0) return;
        LogScroll.Height = IsFullView
            ? Math.Max(MinLogHeight, AvailableHeight)
            : Math.Max(MinLogHeight, Math.Min(_logHeight, AvailableHeight - MinPageHeight));
    }

    private void RootGrid_SizeChanged(object sender, SizeChangedEventArgs e) => FitLog();

    private void LogExpander_Expanding(Expander sender, ExpanderExpandingEventArgs args)
    {
        LogGrip.Visibility = IsFullView ? Visibility.Collapsed : Visibility.Visible;
        DispatcherQueue.TryEnqueue(FitLog);
    }

    /// <summary>Zugeklapptes Protokoll im Vollbild ließe ein leeres Fenster zurück – also Vollbild verlassen.</summary>
    private void LogExpander_Collapsed(Expander sender, ExpanderCollapsedEventArgs args)
    {
        LogGrip.Visibility = Visibility.Collapsed;
        FullViewButton.IsChecked = false;
    }

    /// <summary>Vollbild: Navigation und Seite ausblenden, Protokoll füllt das Fenster. Zurück: alte Höhe.</summary>
    private void FullView_Changed(object sender, RoutedEventArgs e)
    {
        var full = IsFullView;
        Nav.Visibility = full ? Visibility.Collapsed : Visibility.Visible;
        LogGrip.Visibility = !full && LogExpander.IsExpanded ? Visibility.Visible : Visibility.Collapsed;
        LogPanel.Margin = new Thickness(8, full ? 8 : 0, 8, 8);
        FullViewIcon.Glyph = full ? "" : "";
        var hint = Localizer.T(full ? "ui-log-fullview-exit" : "ui-log-fullview");
        ToolTipService.SetToolTip(FullViewButton, hint);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(FullViewButton, hint);
        if (full) LogExpander.IsExpanded = true;
        else LogScroll.Height = _logHeight;   // sofort zurück, sonst blitzt die volle Höhe über der Seite auf
        RootGrid.UpdateLayout();
        FitLog();
    }

    // ------------------------------------------------------ Fensterlage

    private const int DefaultWidth = 1180, DefaultHeight = 860, MinWidth = 640, MinHeight = 480;

    /// <summary>Stellt Position und Größe vom letzten Mal wieder her – nur, wenn sie noch auf einem Bildschirm liegen.</summary>
    private void RestorePlacement()
    {
        var saved = UiSettings.Load().Window;
        if (saved is { Width: >= MinWidth, Height: >= MinHeight })
        {
            var rect = new RectInt32(saved.X, saved.Y, saved.Width, saved.Height);
            // Titelleiste muss sichtbar sein (Bildschirm abgesteckt, Auflösung geändert …)
            var titleBar = new RectInt32(saved.X + 40, saved.Y, Math.Max(1, saved.Width - 80), 32);
            if (DisplayArea.GetFromRect(titleBar, DisplayAreaFallback.None) is not null)
            {
                AppWindow.MoveAndResize(rect);
                _normalBounds = rect;
                if (saved.Maximized && AppWindow.Presenter is OverlappedPresenter presenter) presenter.Maximize();
                return;
            }
        }

        // Erster Start: Standardgröße, aber nie größer als der Arbeitsbereich, und mittig
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var width = Math.Min(DefaultWidth, area.Width - 32);
        var height = Math.Min(DefaultHeight, area.Height - 32);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
    }

    private void AppWindow_Changed(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (!args.DidPositionChange && !args.DidSizeChange) return;
        if (sender.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Restored })
            _normalBounds = new RectInt32(sender.Position.X, sender.Position.Y, sender.Size.Width, sender.Size.Height);
    }

    private void SavePlacement()
    {
        try
        {
            var maximized = AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };
            var settings = UiSettings.Load() with { LogHeight = Math.Round(_logHeight) };
            if (_normalBounds is { } b) settings = settings with { Window = new WindowPlacement(b.X, b.Y, b.Width, b.Height, maximized) };
            settings.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { }
    }

    public bool IsAdmin { get; } = Elevation.IsAdministrator();

    public bool IsBusy => _runner.IsRunning;

    /// <summary>Führt die CLI aus; Ausgabe landet im Protokoll. Liefert den Exitcode oder null, wenn schon etwas läuft.</summary>
    /// <remarks>IList statt IEnumerable: Collection-Ausdrücke wie ["ai", "status"] bekommen so einen festen Typ (List);
    /// sonst warnt CsWinRT (CsWinRT1032, Trimming).</remarks>
    public async Task<int?> RunCliAsync(IList<string> args, string? stdin = null)
    {
        if (_runner.IsRunning)
        {
            await ShowMessageAsync(Localizer.T("ui-busy-title"), Localizer.T("ui-busy"));
            return null;
        }
        var all = args.ToList();
        all.Add("--lang");
        all.Add(Localizer.Language);

        LogExpander.IsExpanded = true;
        BusyRing.IsActive = true;
        CancelButton.IsEnabled = true;
        StatusText.Text = Localizer.T("ui-running");
        _liveStatus = null;
        try
        {
            var code = await _runner.RunAsync(all, stdin);
            // letzte Kennzahlen stehen lassen, bis der nächste Lauf beginnt
            StatusText.Text = Localizer.T("ui-done", code) + (_liveStatus is null ? string.Empty : "  ·  " + _liveStatus);
            AppendLog(Localizer.T("ui-done", code));
            AppendLog(string.Empty);
            return code;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            AppendLog("! " + ex.Message);
            StatusText.Text = ex.Message;
            return -1;
        }
        finally
        {
            BusyRing.IsActive = false;
            CancelButton.IsEnabled = false;
        }
    }

    private const string StatusPrefix = "##status ";
    private string? _liveStatus;

    /// <summary>„##status …“ von der CLI (Token/s, Schritte) geht in die Statuszeile, alles andere ins Protokoll.</summary>
    private void OnCliLine(string line, bool isError)
    {
        if (!isError && line.StartsWith(StatusPrefix, StringComparison.Ordinal))
        {
            _liveStatus = line[StatusPrefix.Length..].Trim();
            if (_runner.IsRunning) StatusText.Text = Localizer.T("ui-running") + "  ·  " + _liveStatus;
            return;
        }
        AppendLog(isError ? "! " + line : line);
    }

    public void AppendLog(string line)
    {
        foreach (var part in line.Replace("\r\n", "\n").Split('\n')) _log.Add(part);
        if (_log.Count > MaxLogLines)
        {
            var keep = _log.Skip(_log.Count - TrimToLines).ToList();
            _log.Clear();
            foreach (var l in keep) _log.Add(l);
        }
        // Ans Ende rollen höchstens einmal je Durchlauf der Nachrichtenschleife, nicht für jede Zeile eines Schwalls
        if (_scrollPending) return;
        _scrollPending = true;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _scrollPending = false;
            LogScroll.UpdateLayout();
            LogScroll.ChangeView(null, LogScroll.ScrollableHeight, null, disableAnimation: true);
        });
    }

    public async Task ShowMessageAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            CloseButtonText = Localizer.T("ui-ok"),
            XamlRoot = Content.XamlRoot,
            RequestedTheme = AppTheme.Current(this),
        };
        await dialog.ShowAsync();
    }

    public async Task<bool> ConfirmAsync(string title, string message, string confirm)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = confirm,
            CloseButtonText = Localizer.T("ui-cancel"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot,
            RequestedTheme = AppTheme.Current(this),
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    public void NavigateTo(string tag)
    {
        var item = Flatten(Nav.MenuItems.Concat(Nav.FooterMenuItems)).FirstOrDefault(i => (string)i.Tag == tag);
        if (item is not null) Nav.SelectedItem = item;
    }

    /// <summary>Einträge samt Untereinträgen (Tools → Profile zusammenführen, Profil-Editor, Regel-Editor, Backup).</summary>
    private static IEnumerable<NavigationViewItem> Flatten(IEnumerable<object> items) =>
        items.OfType<NavigationViewItem>().SelectMany(i => Flatten(i.MenuItems).Prepend(i));

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem { Tag: string tag }) return;
        var page = tag switch
        {
            "capture" => typeof(CapturePage),
            "apply" => typeof(ApplyPage),
            "learn" => typeof(LearnPage),
            "ai" => typeof(AiPage),
            "tools" => typeof(ToolsPage),
            "profiles" => typeof(ProfileEditorPage),
            "rules" => typeof(RulesPage),
            "backup" => typeof(BackupPage),
            "settings" => typeof(SettingsPage),
            "about" => typeof(AboutPage),
            _ => typeof(OverviewPage),
        };
        ContentFrame.Navigate(page);
    }

    private void RestartAdmin_Click(object sender, RoutedEventArgs e)
    {
        if (Elevation.RestartElevated()) Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _runner.Cancel();

    /// <summary>Kopiert das ganze Protokoll in die Zwischenablage; kurze Rückmeldung auf dem Knopf.</summary>
    private async void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (_log.Count == 0) return;
        var data = new global::Windows.ApplicationModel.DataTransfer.DataPackage();
        data.SetText(string.Join(Environment.NewLine, _log));
        global::Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
        CopyButton.Content = Localizer.T("ui-copied");
        await Task.Delay(1500);
        CopyButton.Content = Localizer.T("ui-copy");
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        _log.Clear();
    }
}
