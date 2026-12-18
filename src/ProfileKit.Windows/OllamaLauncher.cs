using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using ProfileKit.Core.Agent;
using static ProfileKit.Core.Text.Localizer;

namespace ProfileKit.Windows;

/// <summary>Ergebnis von <see cref="OllamaLauncher.EnsureRunningAsync"/>.</summary>
public enum OllamaStartState
{
    /// <summary>Der Server antwortete schon.</summary>
    AlreadyRunning,
    /// <summary>profilekit hat <c>ollama serve</c> gestartet, der Server antwortet.</summary>
    Started,
    /// <summary>Gestartet (oder ein Ollama-Prozess lief schon), antwortet aber noch nicht.</summary>
    StillStarting,
    /// <summary>Die Adresse zeigt nicht auf diesen Rechner – dort kann profilekit nichts starten.</summary>
    Remote,
    /// <summary>Kein <c>ollama.exe</c> gefunden.</summary>
    NotInstalled,
    /// <summary>Start fehlgeschlagen, Details in <see cref="OllamaStartResult.Detail"/>.</summary>
    Failed,
}

public sealed record OllamaStartResult(OllamaStartState State, string Url, string? Executable = null, string? Detail = null);

/// <summary>
/// Startet den lokalen Ollama-Server bei Bedarf im Hintergrund (<c>ollama serve</c>, ohne Fenster). Der Server läuft
/// danach unabhängig von profilekit weiter, wie nach einem Start über die Ollama-App.
/// </summary>
[SupportedOSPlatform("windows")]
public static class OllamaLauncher
{
    /// <summary>Wie lange auf die erste Antwort des Servers gewartet wird.</summary>
    public static readonly TimeSpan DefaultWait = TimeSpan.FromSeconds(30);

    /// <summary>
    /// <c>ollama.exe</c> über PATH, sonst an den Orten des Installers (je Benutzer unter
    /// <c>%LOCALAPPDATA%\Programs\Ollama</c>, systemweit unter <c>%ProgramFiles%\Ollama</c>).
    /// </summary>
    public static string? FindExecutable()
    {
        if (AiEnvironment.FindExecutable("ollama") is { } onPath) return onPath;
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama", "ollama.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Ollama", "ollama.exe"),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    /// <summary>Startet <c>ollama serve</c>, wenn der Server unter <paramref name="url"/> nicht antwortet, und wartet auf ihn.</summary>
    public static async Task<OllamaStartResult> EnsureRunningAsync(HttpClient http, string? url, TimeSpan wait, CancellationToken ct)
    {
        var shown = url ?? OpenAiCompatibleChatClient.OllamaDefaultUrl;
        if (await OllamaControl.IsReachableAsync(http, url, TimeSpan.FromSeconds(3), ct).ConfigureAwait(false))
            return new(OllamaStartState.AlreadyRunning, shown);
        if (!OllamaControl.IsLocal(url)) return new(OllamaStartState.Remote, shown);

        // Läuft der Server-Prozess schon (z. B. gerade von der Ollama-App gestartet), nur warten – kein zweiter Start
        string? exe = null;
        if (!IsServerProcessRunning())
        {
            exe = FindExecutable();
            if (exe is null) return new(OllamaStartState.NotInstalled, shown);
            try
            {
                Start(exe, OllamaControl.ServeHostFor(url));
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
            {
                return new(OllamaStartState.Failed, shown, exe, ex.Message);
            }
        }

        var until = DateTime.UtcNow + wait;
        while (DateTime.UtcNow < until)
        {
            await Task.Delay(500, ct).ConfigureAwait(false);
            if (await OllamaControl.IsReachableAsync(http, url, TimeSpan.FromSeconds(2), ct).ConfigureAwait(false))
                return new(exe is null ? OllamaStartState.AlreadyRunning : OllamaStartState.Started, shown, exe);
        }
        return new(OllamaStartState.StillStarting, shown, exe);
    }

    /// <summary>Meldung für Protokoll und Konsole.</summary>
    public static string Describe(OllamaStartResult r) => r.State switch
    {
        OllamaStartState.AlreadyRunning => T("ollama-start-already", r.Url),
        OllamaStartState.Started => T("ollama-start-started", r.Url),
        OllamaStartState.StillStarting => T("ollama-start-starting", r.Url),
        OllamaStartState.Remote => T("ollama-start-remote", r.Url),
        OllamaStartState.NotInstalled => T("ollama-start-missing"),
        _ => T("ollama-start-failed", r.Executable ?? "ollama", r.Detail ?? ""),
    };

    private static bool IsServerProcessRunning()
    {
        var processes = Process.GetProcessesByName("ollama");
        try { return processes.Length > 0; }
        finally { foreach (var p in processes) p.Dispose(); }
    }

    /// <summary>
    /// Über die Shell mit verstecktem Fenster: Der Server erbt so weder Konsole noch Handles von profilekit (seine
    /// Ausgabe landet nicht im Protokoll und hält keine Pipe offen). <c>OLLAMA_HOST</c> erbt er aus diesem Prozess.
    /// </summary>
    private static void Start(string exe, string? host)
    {
        if (host is not null) Environment.SetEnvironmentVariable("OLLAMA_HOST", host);
        using var process = Process.Start(new ProcessStartInfo(exe, "serve")
        {
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
        }) ?? throw new InvalidOperationException("ollama serve");
    }
}
