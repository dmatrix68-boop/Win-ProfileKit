using ProfileKit.Core.Packaging;
using static ProfileKit.Core.Text.Localizer;

namespace ProfileKit.Core.Agent;

/// <summary>KI-Stufen laut SPEC 4.8.</summary>
public static class AiProviders
{
    public const string Auto = "auto";
    public const string ClaudeCode = "claude-code";
    /// <summary>OpenAI Codex CLI (<c>codex exec</c>) – die Kommandozeile zu ChatGPT.</summary>
    public const string Codex = "codex";
    /// <summary>GitHub Copilot CLI (<c>copilot -p</c>).</summary>
    public const string Copilot = "copilot";
    public const string Ollama = "ollama";
    public const string OpenRouter = "openrouter";

    public static readonly string[] All = [Auto, ClaudeCode, Codex, Copilot, Ollama, OpenRouter];

    /// <summary>KI-Anwendungen mit Kommandozeile, die profilekit selbst startet (Stufe 1).</summary>
    public static bool IsAgentCli(string provider) => provider is ClaudeCode or Codex or Copilot;
}

/// <summary>KI-Einstellungen (<c>%LOCALAPPDATA%\Win-ProfileKit\ai.json</c>). Der OpenRouter-Key liegt NICHT hier, sondern in der Anmeldeinformationsverwaltung.</summary>
public sealed record AiSettings
{
    public string Provider { get; init; } = AiProviders.Auto;
    public string? OllamaUrl { get; init; }
    public string? OllamaModel { get; init; }

    /// <summary>
    /// Wie lange ein einzelner Modellaufruf bei Ollama dauern darf (Sekunden, 0 = unbegrenzt). Große lokale Modelle
    /// brauchen mit viel Kontext deutlich länger als die früher fest eingestellten 5 Minuten.
    /// </summary>
    public int OllamaTimeoutSeconds { get; init; } = DefaultOllamaTimeoutSeconds;

    public const int DefaultOllamaTimeoutSeconds = 300;
    public const int MaxOllamaTimeoutSeconds = 7200;

    /// <summary>Timeout für einen Ollama-Aufruf; null = unbegrenzt.</summary>
    public TimeSpan? OllamaTimeout => OllamaTimeoutSeconds <= 0 ? null : TimeSpan.FromSeconds(Math.Min(OllamaTimeoutSeconds, MaxOllamaTimeoutSeconds));

    /// <summary>
    /// Nach 'ai discover' das Ollama-Modell sofort entladen, statt es noch <c>OLLAMA_KEEP_ALIVE</c> lang
    /// (Standard 5 Minuten) im Grafikspeicher zu lassen.
    /// </summary>
    public bool OllamaUnloadAfterRun { get; init; } = true;

    /// <summary>
    /// Beim Start der Oberfläche (und vor 'ai discover' mit Ollama) den lokalen Ollama-Server im Hintergrund starten,
    /// falls er nicht läuft. Standard aus.
    /// </summary>
    public bool OllamaAutoStart { get; init; }

    public string? OpenRouterModel { get; init; }

    /// <summary>Der Benutzer hat bestätigt, dass Pfade und Dateiinhalte an OpenRouter gehen dürfen.</summary>
    public bool OpenRouterConsent { get; init; }

    public int MaxSteps { get; init; } = 30;

    public static string PathFor(string localAppData) => Path.Combine(localAppData, "Win-ProfileKit", "ai.json");

    public static AiSettings Load(string path) => File.Exists(path) ? Json.Read<AiSettings>(path) : new AiSettings();

    public void Save(string path) => Json.Write(path, this);
}

/// <summary>Was auf dem Rechner verfügbar ist.</summary>
public sealed record AiAvailability
{
    public string? ClaudeCodePath { get; init; }
    public string? CodexPath { get; init; }
    public string? CopilotPath { get; init; }
    public IReadOnlyList<string>? OllamaModels { get; init; }   // null = Ollama nicht erreichbar
    public bool OpenRouterKey { get; init; }
}

public sealed record ProviderChoice(string Provider, string? Model, string Reason);

/// <summary>Wählt die KI-Stufe: Agent über die Kommandozeile → Ollama → OpenRouter (SPEC 4.8).</summary>
public static class ProviderSelector
{
    /// <exception cref="InvalidOperationException">Keine Stufe nutzbar; Meldung erklärt, was fehlt.</exception>
    public static ProviderChoice Choose(AiSettings settings, AiAvailability available, string? providerOverride, string? modelOverride)
    {
        var provider = providerOverride ?? settings.Provider;
        if (!AiProviders.All.Contains(provider))
            throw new InvalidOperationException(T("sel-unknown", provider, string.Join(", ", AiProviders.All)));

        if (provider == AiProviders.Auto)
        {
            if (available.ClaudeCodePath is not null) return new(AiProviders.ClaudeCode, modelOverride, T("sel-reason-claude"));
            if (available.CodexPath is not null) return new(AiProviders.Codex, modelOverride, T("sel-reason-codex"));
            if (available.CopilotPath is not null) return new(AiProviders.Copilot, modelOverride, T("sel-reason-copilot"));
            if (available.OllamaModels is { Count: > 0 }) return OllamaChoice(settings, available, modelOverride, T("sel-reason-ollama"));
            if (available.OpenRouterKey && (modelOverride ?? settings.OpenRouterModel) is not null)
                return OpenRouterChoice(settings, available, modelOverride, T("sel-reason-openrouter"));
            throw new InvalidOperationException(T("sel-none"));
        }

        return provider switch
        {
            AiProviders.ClaudeCode => available.ClaudeCodePath is not null
                ? new(provider, modelOverride, T("sel-reason-selected"))
                : throw new InvalidOperationException(T("sel-no-claude")),
            AiProviders.Codex => available.CodexPath is not null
                ? new(provider, modelOverride, T("sel-reason-selected"))
                : throw new InvalidOperationException(T("sel-no-codex")),
            AiProviders.Copilot => available.CopilotPath is not null
                ? new(provider, modelOverride, T("sel-reason-selected"))
                : throw new InvalidOperationException(T("sel-no-copilot")),
            AiProviders.Ollama => OllamaChoice(settings, available, modelOverride, T("sel-reason-selected")),
            _ => OpenRouterChoice(settings, available, modelOverride, T("sel-reason-selected")),
        };
    }

    private static ProviderChoice OllamaChoice(AiSettings s, AiAvailability a, string? model, string reason)
    {
        if (a.OllamaModels is null) throw new InvalidOperationException(T("sel-ollama-off", s.OllamaUrl ?? OpenAiCompatibleChatClient.OllamaDefaultUrl));
        var chosen = model ?? s.OllamaModel ?? a.OllamaModels.FirstOrDefault()
            ?? throw new InvalidOperationException(T("sel-ollama-empty"));
        // "qwen3" passt auf das installierte "qwen3:8b" – Ollama braucht den vollständigen Namen
        var installed = a.OllamaModels.FirstOrDefault(m => m.Equals(chosen, StringComparison.OrdinalIgnoreCase))
            ?? a.OllamaModels.FirstOrDefault(m => m.StartsWith(chosen + ":", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(T("sel-ollama-missing", chosen, string.Join(", ", a.OllamaModels)));
        return new(AiProviders.Ollama, installed, reason);
    }

    private static ProviderChoice OpenRouterChoice(AiSettings s, AiAvailability a, string? model, string reason)
    {
        if (!a.OpenRouterKey) throw new InvalidOperationException(T("sel-no-key"));
        var chosen = model ?? s.OpenRouterModel
            ?? throw new InvalidOperationException(T("sel-no-model"));
        return new(AiProviders.OpenRouter, chosen, reason);
    }
}
