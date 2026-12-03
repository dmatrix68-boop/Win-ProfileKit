using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ProfileKit.App.Services;
using ProfileKit.Core.Agent;
using ProfileKit.Core.Text;
using ProfileKit.Windows;

namespace ProfileKit.App.Pages;

public sealed partial class AiPage : Page
{
    private static readonly HttpClient Http = new();
    private readonly ObservableCollection<SelectableItem> _proposals = [];
    private readonly ObservableCollection<SelectableItem> _plan = [];
    private AiAvailability? _available;
    private bool _loadingProviders;

    public AiPage()
    {
        InitializeComponent();
        ProposalList.ItemsSource = _proposals;
        PlanList.ItemsSource = _plan;
        Loaded += async (_, _) =>
        {
            RefreshProposals();
            await LoadProvidersAsync();
        };
    }

    private string Provider => (ProviderBox.SelectedItem as ComboBoxItem)?.Tag as string ?? AiProviders.Auto;

    // ------------------------------------------------------------ KI-Auswahl

    /// <summary>Füllt die Auswahl mit allen Stufen samt Zustand (gefunden, läuft, Key vorhanden …).</summary>
    private async Task LoadProvidersAsync()
    {
        _loadingProviders = true;
        ProviderRing.IsActive = true;
        var settings = AiSettings.Load(Data.AiSettingsPath);
        var ollama = await AiEnvironment.ProbeOllamaAsync(Http, settings.OllamaUrl, CancellationToken.None);
        _available = await Task.Run(() => AiEnvironment.Availability(ollama, CredentialStore.Read(CredentialStore.OpenRouterTarget) is { Length: > 0 }));

        ProviderBox.Items.Clear();
        foreach (var provider in AiProviders.All)
            ProviderBox.Items.Add(new ComboBoxItem { Content = ProviderLabel(provider, settings, _available), Tag = provider });
        ProviderBox.SelectedIndex = Math.Max(0, Array.IndexOf(AiProviders.All, settings.Provider));
        ProviderRing.IsActive = false;
        _loadingProviders = false;
        UpdateProviderInfo();
    }

    private static string ProviderLabel(string provider, AiSettings settings, AiAvailability a)
    {
        string Missing(bool ok) => ok ? string.Empty : Localizer.T("ui-ai-prov-missing");
        return provider switch
        {
            AiProviders.ClaudeCode => Localizer.T("ui-ai-prov-claude") + Missing(a.ClaudeCodePath is not null),
            AiProviders.Codex => Localizer.T("ui-ai-prov-codex") + Missing(a.CodexPath is not null),
            AiProviders.Copilot => Localizer.T("ui-ai-prov-copilot") + Missing(a.CopilotPath is not null),
            AiProviders.Ollama => Localizer.T("ui-ai-prov-ollama") + Missing(a.OllamaModels is { Count: > 0 }),
            AiProviders.OpenRouter => Localizer.T("ui-ai-prov-openrouter") + Missing(a.OpenRouterKey),
            _ => Localizer.T("ui-ai-prov-auto"),
        };
    }

    /// <summary>Zeigt, was mit der Auswahl tatsächlich verwendet würde – oder was dafür fehlt.</summary>
    private void UpdateProviderInfo()
    {
        if (_available is null) return;
        var settings = AiSettings.Load(Data.AiSettingsPath);
        try
        {
            var model = string.IsNullOrWhiteSpace(ModelBox.Text) ? null : ModelBox.Text.Trim();
            var choice = ProviderSelector.Choose(settings, _available, Provider, model);
            ProviderInfo.Text = Localizer.T("ui-ai-prov-use", choice.Provider + (choice.Model is null ? "" : " · " + choice.Model), choice.Reason)
                                + (choice.Provider == AiProviders.OpenRouter ? " " + Localizer.T("ui-ai-prov-cloud") : string.Empty);
        }
        catch (InvalidOperationException ex)
        {
            ProviderInfo.Text = ex.Message;
        }
    }

    /// <summary>Die Auswahl gilt sofort als Standard (auch für die Kommandozeile und den Stapellauf).</summary>
    private void Provider_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingProviders || ProviderBox.SelectedItem is null) return;
        var settings = AiSettings.Load(Data.AiSettingsPath);
        if (settings.Provider != Provider) (settings with { Provider = Provider }).Save(Data.AiSettingsPath);
        UpdateProviderInfo();
    }

    private void RefreshProposals()
    {
        _proposals.Clear();
        foreach (var p in Data.Proposals.List())
        {
            var summary = Localizer.T("ui-ai-proposal-line", p.Agent, p.Validation.Paths.Count, p.Validation.Keys.Count, p.Validation.Warnings.Count);
            _proposals.Add(new SelectableItem { Id = p.Rule.Id, Title = $"{p.Rule.DisplayName} ({p.Rule.Id})", Subtitle = summary + "\n" + p.Rule.Notes });
        }
    }

    /// <summary>Gemeinsame Argumente; holt bei OpenRouter ohne gespeicherte Zustimmung die Einwilligung ein.</summary>
    private async Task<List<string>?> CommonArgsAsync()
    {
        var args = new List<string> { "--provider", Provider };
        if (!string.IsNullOrWhiteSpace(ModelBox.Text)) { args.Add("--model"); args.Add(ModelBox.Text.Trim()); }
        // auch bei „Automatisch“ fragen, wenn die Wahl auf OpenRouter fällt
        var settings = AiSettings.Load(Data.AiSettingsPath);
        var resolved = Provider;
        if (_available is not null)
        {
            try { resolved = ProviderSelector.Choose(settings, _available, Provider, null).Provider; }
            catch (InvalidOperationException) { /* die CLI meldet, was fehlt */ }
        }
        if (resolved == AiProviders.OpenRouter && !settings.OpenRouterConsent)
        {
            if (!await App.Window!.ConfirmAsync(Localizer.T("ui-cloud-title"), Localizer.T("ai-cloud-warning"), Localizer.T("ui-cloud-accept")))
                return null;
            args.Add("--accept-cloud");
        }
        return args;
    }

    private async void Discover_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(ProgramBox.Text)) { await App.Window!.ShowMessageAsync(Localizer.T("ui-ai-title"), Localizer.T("ui-ai-need-program")); return; }
        if (await CommonArgsAsync() is not { } common) return;
        var args = new List<string> { "ai", "discover", "--app", ProgramBox.Text.Trim() };
        if (!string.IsNullOrWhiteSpace(WingetBox.Text)) { args.Add("--winget"); args.Add(WingetBox.Text.Trim()); }
        args.AddRange(common);
        await App.Window!.RunCliAsync(args);
        RefreshProposals();
    }

    private async void BrowseBatch_Click(object sender, RoutedEventArgs e)
    {
        if (await Pickers.PickFileAsync(App.Window!, ".json") is { } file) BatchFileBox.Text = file;
    }

    private List<string> BatchSource()
    {
        var file = BatchFileBox.Text.Trim();
        if (file.Length == 0) return ["--installed"];
        return [IsOemProject(file) ? "--from-oemproj" : "--from-winget", file];
    }

    /// <summary>OEM-Projekt oder winget-Export am Namen bzw. Inhalt erkennen.</summary>
    private static bool IsOemProject(string file) =>
        file.EndsWith(".oemproj.json", StringComparison.OrdinalIgnoreCase)
        || (File.Exists(file) && File.ReadAllText(file).Contains("\"apps\"", StringComparison.Ordinal));

    // ------------------------------------------------- Trockenlauf und Auswahl

    /// <summary>
    /// Trockenlauf: plant den Stapel wie <c>ai discover --dry-run</c> und zeigt das Ergebnis als Liste. Was die KI
    /// untersuchen würde, ist vorausgewählt; offene Vorschläge lassen sich erneut wählen, der Rest ist nur Anzeige.
    /// </summary>
    private async void BatchPlan_Click(object sender, RoutedEventArgs e)
    {
        var file = BatchFileBox.Text.Trim();
        PlanButton.IsEnabled = false;
        PlanRing.IsActive = true;
        try
        {
            var plan = await Task.Run(() =>
            {
                IReadOnlyList<SourcePackage> packages =
                    file.Length == 0 ? PackageSources.FromInventory(new WingetClient().ListInstalled())
                    : IsOemProject(file) ? PackageSources.FromOemProject(File.ReadAllText(file))
                    : PackageSources.FromWingetExport(File.ReadAllText(file));
                var skipFile = Path.Combine(AppPaths.Home, "rules", "no-settings.list");
                var skip = File.Exists(skipFile) ? PackageSources.ParseSkipList(File.ReadAllText(skipFile)) : [];
                var rejectFile = Path.Combine(AppPaths.Home, "rules", "rejected.list");
                var rejected = File.Exists(rejectFile) ? PackageSources.ParseRejectList(File.ReadAllText(rejectFile)) : [];
                return BatchPlanner.Plan(packages, Data.LoadCatalog(), Data.Proposals.List().Select(p => p.Rule.Id).ToList(), skip, rejectedList: rejected);
            });
            ShowPlan(plan);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or System.Text.Json.JsonException or InvalidDataException or TimeoutException
                                       or System.ComponentModel.Win32Exception)
        {
            await App.Window!.ShowMessageAsync(Localizer.T("ui-ai-batch"), ex.Message);
        }
        finally
        {
            PlanButton.IsEnabled = true;
            PlanRing.IsActive = false;
        }
    }

    private void ShowPlan(IReadOnlyList<BatchItem> plan)
    {
        foreach (var item in _plan) item.PropertyChanged -= PlanItem_Changed;
        _plan.Clear();
        // Zu untersuchende zuerst, dann offene Vorschläge, dann der Rest
        foreach (var item in plan.OrderBy(i => i.Decision switch { BatchDecision.Discover => 0, BatchDecision.HasProposal => 1, _ => 2 })
                                 .ThenBy(i => i.Package.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var entry = new SelectableItem
            {
                Id = item.ModuleId,
                Title = item.Package.Name,
                Subtitle = $"{DecisionLabel(item.Decision)} · {item.ModuleId}" + (item.Package.WingetId is null ? "" : " · " + item.Package.WingetId)
                           + (item.Detail is null ? "" : $" ({item.Detail})"),
                IsSelectable = item.Decision is BatchDecision.Discover or BatchDecision.HasProposal,
                Tag = item.Decision,
                IsSelected = item.Decision == BatchDecision.Discover,
            };
            entry.PropertyChanged += PlanItem_Changed;
            _plan.Add(entry);
        }
        PlanPanel.Visibility = Visibility.Visible;
        PlanRow.Height = new GridLength(1.3, GridUnitType.Star);
        UpdatePlanCount();
    }

    private void PlanItem_Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SelectableItem.IsSelected)) UpdatePlanCount();
    }

    private void UpdatePlanCount() =>
        PlanCount.Text = Localizer.T("ui-ai-batch-count", _plan.Count(p => p.IsSelected), _plan.Count(p => p.IsSelectable), _plan.Count);

    private void PlanSelectOpen_Click(object sender, RoutedEventArgs e)
    {
        foreach (var p in _plan) p.IsSelected = p.Tag is BatchDecision.Discover;
    }

    private void PlanSelectNone_Click(object sender, RoutedEventArgs e)
    {
        foreach (var p in _plan) p.IsSelected = false;
    }

    private void PlanDiscard_Click(object sender, RoutedEventArgs e)
    {
        _plan.Clear();
        PlanPanel.Visibility = Visibility.Collapsed;
        PlanRow.Height = new GridLength(0);
    }

    private static string DecisionLabel(BatchDecision d) => d switch
    {
        BatchDecision.Discover => Localizer.T("batch-discover"),
        BatchDecision.HasRule => Localizer.T("batch-hasrule"),
        BatchDecision.HasProposal => Localizer.T("batch-hasproposal"),
        BatchDecision.NoSettings => Localizer.T("batch-nosettings"),
        BatchDecision.Rejected => Localizer.T("batch-rejected"),
        _ => Localizer.T("batch-conflict"),
    };

    /// <summary>
    /// Stapellauf. Mit Trockenlauf-Liste nur die angekreuzten Programme (<c>--only</c>; offene Vorschläge mit
    /// <c>--retry</c>), sonst wie bisher alle zu untersuchenden.
    /// </summary>
    private async void BatchRun_Click(object sender, RoutedEventArgs e)
    {
        var selected = _plan.Where(p => p.IsSelected && p.IsSelectable).ToList();
        if (_plan.Count > 0 && selected.Count == 0)
        {
            await App.Window!.ShowMessageAsync(Localizer.T("ui-ai-batch"), Localizer.T("ui-ai-batch-none"));
            return;
        }
        if (await CommonArgsAsync() is not { } common) return;
        var args = new List<string> { "ai", "discover" };
        args.AddRange(BatchSource());
        if (selected.Count > 0)
        {
            args.Add("--only");
            args.Add(string.Join(',', selected.Select(p => p.Id)));
            if (selected.Any(p => p.Tag is BatchDecision.HasProposal)) args.Add("--retry");
        }
        var limit = LimitBox.Value;
        if (!double.IsNaN(limit) && limit > 0) { args.Add("--limit"); args.Add(((int)limit).ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        args.AddRange(common);
        await App.Window!.RunCliAsync(args);
        RefreshProposals();
        if (_plan.Count > 0) PlanDiscard_Click(sender, e);   // Plan ist durch die neuen Vorschläge überholt
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshProposals();

    private List<string> SelectedIds() => _proposals.Where(p => p.IsSelected).Select(p => p.Id).ToList();

    private async void Show_Click(object sender, RoutedEventArgs e)
    {
        foreach (var id in SelectedIds()) await App.Window!.RunCliAsync(["ai", "proposals", "--show", id]);
    }

    private async void Accept_Click(object sender, RoutedEventArgs e)
    {
        var ids = SelectedIds();
        if (ids.Count == 0) { await App.Window!.ShowMessageAsync(Localizer.T("ui-ai-proposals"), Localizer.T("ui-no-selection")); return; }
        var all = ids.Count == _proposals.Count;
        var targets = all ? new List<string> { "all" } : ids;
        foreach (var id in targets)
        {
            var args = new List<string> { "ai", "accept", id };
            if (ForceBox.IsChecked == true) args.Add("--force");
            if (await App.Window!.RunCliAsync(args) is null) break;
        }
        RefreshProposals();
    }

    private async void Reject_Click(object sender, RoutedEventArgs e)
    {
        var ids = SelectedIds();
        if (ids.Count == 0) return;
        if (!await App.Window!.ConfirmAsync(Localizer.T("ui-ai-reject"), Localizer.T("ui-ai-reject-confirm", ids.Count), Localizer.T("ui-ai-reject"))) return;
        foreach (var id in ids)
            if (await App.Window!.RunCliAsync(["ai", "reject", id]) is null) break;
        RefreshProposals();
    }
}
