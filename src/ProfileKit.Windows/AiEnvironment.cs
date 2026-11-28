using System.Diagnostics;
using System.Runtime.Versioning;
using ProfileKit.Core.Agent;
using ProfileKit.Core.Mcp;

namespace ProfileKit.Windows;

/// <summary>Eine auf dem Rechner gefundene KI-Anwendung.</summary>
public sealed record AiApp(string Name, string Kind, string? Location, string Integration);

/// <summary>Erkennt KI-Anwendungen (SPEC 4.8) und bindet den MCP-Server ein.</summary>
[SupportedOSPlatform("windows")]
public static class AiEnvironment
{
    private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string AppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    public static IReadOnlyList<AiApp> Detect()
    {
        var apps = new List<AiApp>();

        foreach (var dir in ClaudeDesktopConfigDirectories(includeMissing: false))
            apps.Add(new("Claude Desktop", "desktop", dir, "MCP: profilekit mcp install"));
        if (FindPackage("OpenAI.ChatGPT-Desktop_") is { } chatgpt)
            apps.Add(new("ChatGPT", "desktop", chatgpt, "MCP: profilekit mcp config (manual)"));
        if (FindPackage("Microsoft.Copilot_") is { } copilot)
            apps.Add(new("Microsoft Copilot", "desktop", copilot, "MCP: profilekit mcp config (manual)"));

        if (FindAgent(AiProviders.ClaudeCode) is { } claude) apps.Add(new("Claude Code", "cli", claude, "ai discover --provider claude-code"));
        if (FindAgent(AiProviders.Codex) is { } codex) apps.Add(new("Codex CLI (ChatGPT)", "cli", codex, "ai discover --provider codex"));
        if (FindAgent(AiProviders.Copilot) is { } ghcp) apps.Add(new("GitHub Copilot CLI", "cli", ghcp, "ai discover --provider copilot"));
        return apps;
    }

    /// <summary>
    /// Mögliche Konfigurationsordner von Claude Desktop: klassische Installation (<c>%APPDATA%\Claude</c>)
    /// und MSIX-Installation (virtualisiert unter <c>Packages\Claude_*\LocalCache\Roaming\Claude</c>).
    /// </summary>
    public static IReadOnlyList<string> ClaudeDesktopConfigDirectories(bool includeMissing)
    {
        var dirs = new List<string>();
        var classic = Path.Combine(AppData, "Claude");
        if (includeMissing || Directory.Exists(classic) || File.Exists(Path.Combine(LocalAppData, "AnthropicClaude", "claude.exe")))
            dirs.Add(classic);
        var packages = Path.Combine(LocalAppData, "Packages");
        if (Directory.Exists(packages))
        {
            foreach (var pkg in Directory.EnumerateDirectories(packages, "Claude_*"))
            {
                var virtualized = Path.Combine(pkg, "LocalCache", "Roaming", "Claude");
                if (includeMissing || Directory.Exists(virtualized)) dirs.Add(virtualized);
            }
        }
        return dirs.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Trägt profilekit als MCP-Server in Claude Desktop ein. Liefert die geänderten Dateien.</summary>
    public static IReadOnlyList<string> InstallIntoClaudeDesktop(string exePath)
    {
        var dirs = ClaudeDesktopConfigDirectories(includeMissing: false);
        if (dirs.Count == 0) throw new InvalidOperationException("Claude Desktop was not found.");
        var changed = new List<string>();
        foreach (var dir in dirs)
        {
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "claude_desktop_config.json");
            var existing = File.Exists(file) ? File.ReadAllText(file) : null;
            if (existing is not null) File.Copy(file, file + ".bak", overwrite: true);
            File.WriteAllText(file, McpClientConfig.AddServer(existing, exePath, ["mcp", "--agent", "claude-desktop"]));
            changed.Add(file);
        }
        return changed;
    }

    public static IReadOnlyList<string> UninstallFromClaudeDesktop()
    {
        var changed = new List<string>();
        foreach (var dir in ClaudeDesktopConfigDirectories(includeMissing: false))
        {
            var file = Path.Combine(dir, "claude_desktop_config.json");
            if (!File.Exists(file)) continue;
            var json = File.ReadAllText(file);
            if (!McpClientConfig.Contains(json)) continue;
            File.WriteAllText(file, McpClientConfig.RemoveServer(json));
            changed.Add(file);
        }
        return changed;
    }

    /// <summary>Pfad der Kommandozeile zu einer KI-Stufe (claude, codex, copilot) oder null.</summary>
    public static string? FindAgent(string provider) => provider switch
    {
        AiProviders.ClaudeCode => FindExecutable("claude"),
        AiProviders.Codex => FindExecutable("codex"),
        // Aliase unter WindowsApps gehören zu Store-Apps (z. B. Microsoft Copilot) – nicht die GitHub Copilot CLI
        AiProviders.Copilot => FindExecutable("copilot") is { } p && !p.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) ? p : null,
        _ => null,
    };

    /// <summary>Was auf diesem Rechner verfügbar ist – für <see cref="ProviderSelector"/>.</summary>
    public static AiAvailability Availability(IReadOnlyList<string>? ollamaModels, bool openRouterKey) => new()
    {
        ClaudeCodePath = FindAgent(AiProviders.ClaudeCode),
        CodexPath = FindAgent(AiProviders.Codex),
        CopilotPath = FindAgent(AiProviders.Copilot),
        OllamaModels = ollamaModels,
        OpenRouterKey = openRouterKey,
    };

    public static string? FindExecutable(string name)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var extra = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"),
            Path.Combine(AppData, "npm"),
        };
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Concat(extra))
        {
            foreach (var ext in new[] { ".exe", ".cmd", ".bat" })
            {
                try
                {
                    var candidate = Path.Combine(dir.Trim('"'), name + ext);
                    if (File.Exists(candidate)) return candidate;
                }
                catch (ArgumentException) { /* ungültiger PATH-Eintrag */ }
            }
        }
        return null;
    }

    private static string? FindPackage(string prefix)
    {
        var packages = Path.Combine(LocalAppData, "Packages");
        return Directory.Exists(packages) ? Directory.EnumerateDirectories(packages, prefix + "*").FirstOrDefault() : null;
    }

    /// <summary>Prüft Ollama; liefert installierte Modelle oder null, wenn nicht erreichbar.</summary>
    public static async Task<IReadOnlyList<string>?> ProbeOllamaAsync(HttpClient http, string? url, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            return (await ModelCatalog.OllamaAsync(http, url, cts.Token).ConfigureAwait(false)).Select(m => m.Id).ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or OperationCanceledException)
        {
            return null;
        }
    }
}

/// <summary>
/// Stufe 1b: KI-Anwendungen mit Kommandozeile, die profilekit ohne Oberfläche startet – jeweils nur mit dem eigenen
/// MCP-Server (lesende Werkzeuge, Vorschläge nur über <c>propose_rule</c>). Die Aufgabe geht über stdin bzw. als
/// Argument, nie über eine Shell; Arbeitsordner ist ein leerer Temp-Ordner.
/// </summary>
[SupportedOSPlatform("windows")]
public abstract class AgentCliRunner(string executable, string profileKitExe)
{
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(15);

    protected string Executable { get; } = executable;
    protected string ProfileKitExe { get; } = profileKitExe;

    /// <summary>Name für Meldungen, z. B. „Claude Code“.</summary>
    public abstract string DisplayName { get; }

    /// <summary>
    /// Startet die Anwendung. <paramref name="onEvent"/> erhält ausgewertete Ereignisse (Text, Werkzeuge, Statistik),
    /// <paramref name="onRaw"/> alle übrigen Zeilen. Liefert Exitcode und Statistik des Laufs.
    /// </summary>
    public abstract (int ExitCode, RunStats Stats) Run(string prompt, string? model, Action<AgentEvent, RunStats> onEvent, Action<string> onRaw);

    /// <summary>Wertet eine Zeile der Standardausgabe aus; null = unverändert ausgeben.</summary>
    protected virtual AgentEvent? ParseLine(string line, RunStats stats) => null;

    public static AgentCliRunner For(string provider, string profileKitExe) => provider switch
    {
        AiProviders.ClaudeCode => new ClaudeCodeRunner(Find("claude", AiProviders.ClaudeCode), profileKitExe),
        AiProviders.Codex => new CodexRunner(Find("codex", AiProviders.Codex), profileKitExe),
        AiProviders.Copilot => new CopilotCliRunner(Find("copilot", AiProviders.Copilot), profileKitExe),
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
    };

    private static string Find(string name, string provider) =>
        AiEnvironment.FindAgent(provider) ?? throw new InvalidOperationException(ProfileKit.Core.Text.Localizer.T(provider switch
        {
            AiProviders.Codex => "sel-no-codex",
            AiProviders.Copilot => "sel-no-copilot",
            _ => "sel-no-claude",
        }));

    /// <summary>
    /// Startet ein Programm ohne Shell. npm-Starter (<c>.cmd</c>) werden möglichst zu <c>node &lt;skript&gt;</c> aufgelöst,
    /// sonst über <c>cmd /d /c</c> gestartet – dann darf kein Argument Zeilenumbrüche enthalten.
    /// </summary>
    protected (int ExitCode, RunStats Stats) Start(IReadOnlyList<string> args, string? stdin, Action<AgentEvent, RunStats> onEvent, Action<string> onRaw,
        string? npmPackage = null, string? npmBin = null)
    {
        var stats = new RunStats();
        var watch = Stopwatch.StartNew();
        var gate = new object();
        var fileName = Executable;
        var prefix = new List<string>();
        if (Executable.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || Executable.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
        {
            if (npmPackage is not null && ResolveNpmShim(Executable, npmPackage, npmBin ?? Path.GetFileNameWithoutExtension(Executable)) is { } shim)
            {
                fileName = shim.Node;
                prefix.Add(shim.Script);
            }
            else
            {
                if (args.Any(a => a.Contains('\n') || a.Contains('\r')))
                    throw new InvalidOperationException($"{DisplayName}: {Executable} could not be resolved to node + script; multi-line arguments cannot be passed through cmd.exe.");
                fileName = "cmd.exe";
                prefix.AddRange(["/d", "/c", Executable]);
            }
        }

        var workDir = Path.Combine(Path.GetTempPath(), "Win-ProfileKit", "agent-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        try
        {
            var psi = new ProcessStartInfo(fileName)
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = workDir,
            };
            foreach (var a in prefix.Concat(args)) psi.ArgumentList.Add(a);

            using var process = Process.Start(psi) ?? throw new InvalidOperationException($"{DisplayName} could not be started.");
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data is null) return;
                lock (gate)
                {
                    if (ParseLine(e.Data, stats) is { } ev) onEvent(ev, stats);
                    else onRaw(e.Data);
                }
            };
            process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (gate) onRaw(e.Data); };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            if (stdin is not null) process.StandardInput.Write(stdin);
            process.StandardInput.Close();

            if (!process.WaitForExit(Timeout))
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                throw new TimeoutException($"{DisplayName} did not finish within {Timeout.TotalMinutes:0} minutes.");
            }
            process.WaitForExit();
            if (stats.WallTime == TimeSpan.Zero) stats.WallTime = watch.Elapsed;
            return (process.ExitCode, stats);
        }
        finally
        {
            try { Directory.Delete(workDir, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>npm legt global <c>&lt;name&gt;.cmd</c> an, das <c>node node_modules\&lt;paket&gt;\&lt;bin&gt;</c> startet.</summary>
    internal static (string Node, string Script)? ResolveNpmShim(string cmdPath, string package, string bin)
    {
        var dir = Path.GetDirectoryName(cmdPath)!;
        var packageDir = Path.Combine([dir, "node_modules", .. package.Split('/')]);
        var manifest = Path.Combine(packageDir, "package.json");
        if (!File.Exists(manifest)) return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifest));
            var binNode = doc.RootElement.TryGetProperty("bin", out var b) ? b : default;
            var relative = binNode.ValueKind switch
            {
                System.Text.Json.JsonValueKind.String => binNode.GetString(),
                System.Text.Json.JsonValueKind.Object when binNode.TryGetProperty(bin, out var entry) => entry.GetString(),
                _ => null,
            };
            if (relative is null) return null;
            var script = Path.GetFullPath(Path.Combine(packageDir, relative));
            var node = File.Exists(Path.Combine(dir, "node.exe")) ? Path.Combine(dir, "node.exe") : AiEnvironment.FindExecutable("node");
            return File.Exists(script) && node is not null ? (node, script) : null;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException or InvalidOperationException) { return null; }
    }

    protected string WriteTempFile(string content)
    {
        var file = Path.Combine(Path.GetTempPath(), $"profilekit-mcp-{Guid.NewGuid():N}.json");
        File.WriteAllText(file, content);
        return file;
    }
}

/// <summary>
/// Claude Code (<c>claude -p</c>): nur die profilekit-Werkzeuge sowie Websuche/-abruf; Shell, Dateizugriff und
/// Bearbeiten sind gesperrt.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ClaudeCodeRunner(string claudePath, string profileKitExe) : AgentCliRunner(claudePath, profileKitExe)
{
    public static readonly string[] AllowedTools = ["mcp__" + McpClientConfig.ServerName, "WebSearch", "WebFetch"];
    public static readonly string[] DisallowedTools = ["Bash", "PowerShell", "Edit", "Write", "MultiEdit", "NotebookEdit", "Read", "Glob", "Grep", "Task"];

    public override string DisplayName => "Claude Code";

    private readonly AgentCliOutput.ClaudeState _state = new();

    protected override AgentEvent? ParseLine(string line, RunStats stats) => AgentCliOutput.ParseClaude(line, stats, _state);

    public override (int ExitCode, RunStats Stats) Run(string prompt, string? model, Action<AgentEvent, RunStats> onEvent, Action<string> onRaw)
    {
        var config = WriteTempFile(McpClientConfig.AddServer(null, ProfileKitExe, ["mcp", "--agent", "claude-code"]));
        try
        {
            var args = new List<string>
            {
                "-p",
                "--mcp-config", config,
                "--strict-mcp-config",
                "--allowedTools", string.Join(',', AllowedTools),
                "--disallowedTools", string.Join(',', DisallowedTools),
                // laufende Ereignisse mit Werkzeugaufrufen, Token und am Ende Kosten/Dauer
                "--output-format", "stream-json",
                "--verbose",
            };
            if (!string.IsNullOrEmpty(model)) { args.Add("--model"); args.Add(model); }
            // Aufgabe über stdin – keine Probleme mit Anführungszeichen und Längenbegrenzung der Kommandozeile
            return Start(args, prompt, onEvent, onRaw, "@anthropic-ai/claude-code", "claude");
        }
        finally
        {
            try { File.Delete(config); } catch (IOException) { }
        }
    }
}

/// <summary>
/// OpenAI Codex CLI (<c>codex exec</c>, Anmeldung mit dem ChatGPT-Konto). Der MCP-Server wird per <c>-c</c> übergeben,
/// <c>~/.codex/config.toml</c> bleibt unverändert. Die Sandbox ist schreibgeschützt; die eingebaute Shell lässt sich bei
/// Codex nicht abschalten, kann aber nichts verändern.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class CodexRunner(string codexPath, string profileKitExe) : AgentCliRunner(codexPath, profileKitExe)
{
    public override string DisplayName => "Codex CLI";

    protected override AgentEvent? ParseLine(string line, RunStats stats) => AgentCliOutput.ParseCodex(line, stats);

    public override (int ExitCode, RunStats Stats) Run(string prompt, string? model, Action<AgentEvent, RunStats> onEvent, Action<string> onRaw)
    {
        // --json: Ereignisse als JSON-Zeilen inkl. Token-Verbrauch je Runde
        var args = new List<string> { "exec", "--json", "--skip-git-repo-check", "--sandbox", "read-only" };
        foreach (var o in McpClientConfig.CodexOverrides(ProfileKitExe, ["mcp", "--agent", "codex"])) { args.Add("-c"); args.Add(o); }
        if (!string.IsNullOrEmpty(model)) { args.Add("--model"); args.Add(model); }
        args.Add("-");   // Aufgabe von stdin lesen
        return Start(args, prompt, onEvent, onRaw, "@openai/codex", "codex");
    }
}

/// <summary>
/// GitHub Copilot CLI (<c>copilot -p</c>). Erlaubt sind nur die Werkzeuge des profilekit-Servers; Shell und
/// Schreiben sind ausdrücklich gesperrt. Die Aufgabe geht als Argument (ohne Shell, siehe <see cref="AgentCliRunner.Start"/>).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class CopilotCliRunner(string copilotPath, string profileKitExe) : AgentCliRunner(copilotPath, profileKitExe)
{
    public override string DisplayName => "GitHub Copilot CLI";

    /// <remarks>Copilot meldet seinen Verbrauch selbst als Text am Ende; der landet unverändert im Protokoll.</remarks>
    public override (int ExitCode, RunStats Stats) Run(string prompt, string? model, Action<AgentEvent, RunStats> onEvent, Action<string> onRaw)
    {
        var config = WriteTempFile(McpClientConfig.CopilotConfig(ProfileKitExe, ["mcp", "--agent", "copilot"]));
        try
        {
            var args = new List<string>
            {
                "-p", prompt,
                "--additional-mcp-config", "@" + config,
                "--allow-tool", McpClientConfig.ServerName,
                "--deny-tool", "shell",
                "--deny-tool", "write",
            };
            if (!string.IsNullOrEmpty(model)) { args.Add("--model"); args.Add(model); }
            return Start(args, stdin: null, onEvent, onRaw, "@github/copilot", "copilot");
        }
        finally
        {
            try { File.Delete(config); } catch (IOException) { }
        }
    }
}
