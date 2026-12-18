using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ProfileKit.Core.Agent;

/// <summary>Ein Modell, das Ollama gerade im Speicher hält (<c>/api/ps</c>).</summary>
public sealed record OllamaLoadedModel(string Name, long SizeBytes, long VramBytes, DateTimeOffset? ExpiresAt);

/// <summary>
/// Steuerung über die native Ollama-API, die die OpenAI-kompatible Schnittstelle nicht bietet: geladene Modelle
/// abfragen und ein Modell aus dem Speicher werfen (<c>keep_alive: 0</c>). Ohne das hält Ollama ein großes Modell
/// nach dem letzten Aufruf noch <c>OLLAMA_KEEP_ALIVE</c> lang (Standard 5 Minuten) im Grafikspeicher.
/// </summary>
public static class OllamaControl
{
    private static string Base(string? url) => (url ?? OpenAiCompatibleChatClient.OllamaDefaultUrl).TrimEnd('/');

    public static async Task<IReadOnlyList<OllamaLoadedModel>> LoadedAsync(HttpClient http, string? url, CancellationToken ct)
    {
        var json = await http.GetStringAsync(Base(url) + "/api/ps", ct).ConfigureAwait(false);
        return ParseLoaded(json);
    }

    public static IReadOnlyList<OllamaLoadedModel> ParseLoaded(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array) return [];
        static long Long(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;
        var list = new List<OllamaLoadedModel>();
        foreach (var m in models.EnumerateArray())
        {
            var name = m.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } s ? s
                : m.TryGetProperty("model", out var mo) ? mo.GetString() ?? "" : "";
            DateTimeOffset? expires = m.TryGetProperty("expires_at", out var ex) && ex.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(ex.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null;
            list.Add(new OllamaLoadedModel(name, Long(m, "size"), Long(m, "size_vram"), expires));
        }
        return list;
    }

    /// <summary>Anfrage, die nichts erzeugt und das Modell sofort entlädt.</summary>
    public static JsonObject BuildUnloadRequest(string model) => new() { ["model"] = model, ["keep_alive"] = 0 };

    /// <summary>Entlädt ein Modell. Ist es gar nicht geladen, passiert nichts.</summary>
    public static async Task UnloadAsync(HttpClient http, string? url, string model, CancellationToken ct)
    {
        using var content = new StringContent(BuildUnloadRequest(model).ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(Base(url) + "/api/generate", content, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            throw new InvalidOperationException($"ollama: HTTP {(int)response.StatusCode} – {(text.Length <= 300 ? text : text[..300] + "…")}");
        }
    }

    /// <summary>
    /// Ob die Adresse auf diesen Rechner zeigt (localhost, 127.x, ::1). Nur dann kann profilekit den Server selbst starten.
    /// </summary>
    public static bool IsLocal(string? url)
    {
        if (!Uri.TryCreate(Base(url), UriKind.Absolute, out var uri)) return false;
        if (uri.IsLoopback) return true;
        return uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Wert für <c>OLLAMA_HOST</c>, damit <c>ollama serve</c> dort lauscht, wo profilekit ihn sucht; null = Standard
    /// (127.0.0.1:11434) genügt bzw. die Adresse ist nicht lokal.
    /// </summary>
    public static string? ServeHostFor(string? url)
    {
        if (!IsLocal(url) || !Uri.TryCreate(Base(url), UriKind.Absolute, out var uri)) return null;
        return uri.Port == DefaultPort ? null : $"127.0.0.1:{uri.Port.ToString(CultureInfo.InvariantCulture)}";
    }

    public const int DefaultPort = 11434;

    /// <summary>Kurzer Lebenstest über <c>/api/version</c>; false bei jedem Fehler.</summary>
    public static async Task<bool> IsReachableAsync(HttpClient http, string? url, TimeSpan timeout, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            using var response = await http.GetAsync(Base(url) + "/api/version", cts.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or InvalidOperationException)
        {
            if (ct.IsCancellationRequested) throw;
            return false;
        }
    }

    /// <summary>Entlädt alle geladenen Modelle; liefert ihre Namen.</summary>
    public static async Task<IReadOnlyList<string>> UnloadAllAsync(HttpClient http, string? url, CancellationToken ct)
    {
        var loaded = await LoadedAsync(http, url, ct).ConfigureAwait(false);
        foreach (var m in loaded) await UnloadAsync(http, url, m.Name, ct).ConfigureAwait(false);
        return loaded.Select(m => m.Name).ToList();
    }
}
