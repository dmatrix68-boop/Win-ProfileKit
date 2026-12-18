using Microsoft.UI.Xaml;
using ProfileKit.App.Services;
using ProfileKit.Core.Agent;
using ProfileKit.Core.Text;
using ProfileKit.Windows;

namespace ProfileKit.App;

public partial class App : Application
{
    public static MainWindow? Window { get; private set; }

    public App()
    {
        // Sprache vor dem ersten XAML setzen – alle {l:Loc}-Texte werden beim Laden aufgelöst
        Localizer.SetLanguage(UiSettings.Load().Language);
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Window = new MainWindow();
        // --page <capture|apply|learn|ai|tools|profiles|rules|backup|settings|about>: direkt eine Seite öffnen (auch für den Starttest in der CI)
        var cmd = Environment.GetCommandLineArgs();
        var i = Array.FindIndex(cmd, a => a.Equals("--page", StringComparison.OrdinalIgnoreCase));
        if (i >= 0 && i + 1 < cmd.Length) Window.NavigateTo(cmd[i + 1]);
        Window.Activate();
        StartOllamaIfWanted(Window);
    }

    /// <summary>
    /// Einstellung „Ollama beim Start starten“: im Hintergrund, ohne die Oberfläche aufzuhalten. Ins Protokoll kommt
    /// nur etwas, wenn profilekit etwas getan hat oder es nicht ging – läuft Ollama schon, bleibt es still.
    /// </summary>
    private static void StartOllamaIfWanted(MainWindow window)
    {
        AiSettings settings;
        try { settings = AiSettings.Load(Data.AiSettingsPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { return; }
        if (!settings.OllamaAutoStart) return;

        _ = Task.Run(async () =>
        {
            OllamaStartResult result;
            try
            {
                using var http = new HttpClient();
                result = await OllamaLauncher.EnsureRunningAsync(http, settings.OllamaUrl, OllamaLauncher.DefaultWait, CancellationToken.None);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                result = new(OllamaStartState.Failed, settings.OllamaUrl ?? OpenAiCompatibleChatClient.OllamaDefaultUrl, Detail: ex.Message);
            }
            if (result.State == OllamaStartState.AlreadyRunning) return;
            var line = OllamaLauncher.Describe(result);
            window.DispatcherQueue.TryEnqueue(() => window.AppendLog(result.State == OllamaStartState.Started ? line : "! " + line));
        });
    }
}
