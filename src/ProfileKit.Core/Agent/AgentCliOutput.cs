using System.Text.Json;
using ProfileKit.Core.Mcp;

namespace ProfileKit.Core.Agent;

/// <summary>Was aus einer Ausgabezeile einer KI-Kommandozeile angezeigt werden soll.</summary>
public sealed record AgentEvent
{
    /// <summary>Antworttext der KI.</summary>
    public string? Text { get; init; }
    /// <summary>Werkzeugaufruf (ohne Präfix des MCP-Servers) und seine Argumente.</summary>
    public string? Tool { get; init; }
    public string? ToolArguments { get; init; }
    /// <summary>Befehl der eingebauten Shell (nur Codex, Sandbox schreibgeschützt).</summary>
    public string? Command { get; init; }
    public string? Error { get; init; }
    /// <summary>Letzte Zeile des Laufs – die Statistik ist vollständig.</summary>
    public bool Final { get; init; }
    /// <summary>Die Statistik hat sich geändert (für die Statuszeile).</summary>
    public bool StatsChanged { get; init; }
}

/// <summary>
/// Liest die JSON-Ausgabe von Claude Code (<c>--output-format stream-json</c>) und Codex (<c>exec --json</c>):
/// Text, Werkzeugaufrufe und Token-Verbrauch. Unbekannte Ereignisse werden ignoriert; Zeilen, die kein JSON sind,
/// liefern null und werden vom Aufrufer unverändert ausgegeben.
/// </summary>
public static class AgentCliOutput
{
    private const string McpPrefix = "mcp__" + McpClientConfig.ServerName + "__";

    /// <summary>Zustand je Lauf: Claude meldet eine Antwort in mehreren Ereignissen mit gleicher Nachrichten-ID.</summary>
    public sealed class ClaudeState
    {
        internal string? LastMessageId;
    }

    public static AgentEvent? ParseClaude(string line, RunStats stats, ClaudeState state)
    {
        if (!TryParse(line, out var doc)) return null;
        using (doc)
        {
            var root = doc!.RootElement;
            switch (Str(root, "type"))
            {
                case "assistant" when root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object:
                {
                    var changed = false;
                    var id = Str(message, "id");
                    if (id is null || id != state.LastMessageId)
                    {
                        state.LastMessageId = id;
                        if (message.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
                        {
                            var input = Long(usage, "input_tokens") + Long(usage, "cache_creation_input_tokens") + Long(usage, "cache_read_input_tokens");
                            stats.AddCall(new TokenUsage(input, Long(usage, "output_tokens"), Long(usage, "cache_read_input_tokens")), TimeSpan.Zero);
                            changed = true;
                        }
                    }
                    string? text = null, tool = null, args = null;
                    if (message.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var part in content.EnumerateArray())
                        {
                            switch (Str(part, "type"))
                            {
                                case "text": text = (text is null ? "" : text + "\n") + Str(part, "text"); break;
                                case "tool_use":
                                    tool = Str(part, "name") is { } n && n.StartsWith(McpPrefix, StringComparison.Ordinal) ? n[McpPrefix.Length..] : Str(part, "name");
                                    args = part.TryGetProperty("input", out var input) ? input.GetRawText() : null;
                                    stats.ToolCalls++;
                                    break;
                            }
                        }
                    }
                    return new AgentEvent { Text = text, Tool = tool, ToolArguments = args, StatsChanged = changed };
                }
                case "result":
                {
                    // Abschluss: maßgebliche Summen statt der laufend gezählten Werte
                    if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
                    {
                        stats.PromptTokens = Long(usage, "input_tokens") + Long(usage, "cache_creation_input_tokens") + Long(usage, "cache_read_input_tokens");
                        stats.CompletionTokens = Long(usage, "output_tokens");
                        stats.CachedTokens = Long(usage, "cache_read_input_tokens");
                    }
                    if (Long(root, "num_turns") is > 0 and var turns) stats.ModelCalls = (int)turns;
                    if (Long(root, "duration_api_ms") is > 0 and var api) stats.ModelTime = TimeSpan.FromMilliseconds(api);
                    if (Long(root, "duration_ms") is > 0 and var total) stats.WallTime = TimeSpan.FromMilliseconds(total);
                    if (root.TryGetProperty("total_cost_usd", out var cost) && cost.ValueKind == JsonValueKind.Number && cost.TryGetDecimal(out var c)) stats.Cost = c;
                    var isError = root.TryGetProperty("is_error", out var e) && e.ValueKind == JsonValueKind.True;
                    var result = Str(root, "result");
                    return new AgentEvent
                    {
                        Final = true,
                        StatsChanged = true,
                        Error = isError ? result ?? Str(root, "subtype") : null,
                        // Der Text kam schon als letzte assistant-Nachricht – nicht doppelt ausgeben
                    };
                }
                default:
                    return new AgentEvent();
            }
        }
    }

    public static AgentEvent? ParseCodex(string line, RunStats stats)
    {
        if (!TryParse(line, out var doc)) return null;
        using (doc)
        {
            var root = doc!.RootElement;
            var type = Str(root, "type");

            // Aktuelles Format (codex exec --json): thread/turn/item-Ereignisse
            if (type is "item.started" or "item.completed" && root.TryGetProperty("item", out var item))
            {
                var kind = Str(item, "type");
                if (type == "item.completed" && kind is "agent_message") return new AgentEvent { Text = Str(item, "text") };
                if (type == "item.started" && kind is "mcp_tool_call")
                {
                    stats.ToolCalls++;
                    return new AgentEvent { Tool = Str(item, "tool"), ToolArguments = item.TryGetProperty("arguments", out var a) ? a.GetRawText() : null };
                }
                if (type == "item.started" && kind is "command_execution") return new AgentEvent { Command = Str(item, "command") };
                return new AgentEvent();
            }
            if (type == "turn.completed" && root.TryGetProperty("usage", out var usage))
            {
                stats.AddCall(new TokenUsage(Long(usage, "input_tokens"), Long(usage, "output_tokens"), Long(usage, "cached_input_tokens")), TimeSpan.Zero);
                return new AgentEvent { StatsChanged = true };
            }
            if (type is "turn.failed" or "error")
            {
                var message = root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object ? Str(err, "message") : Str(root, "message");
                return new AgentEvent { Error = message ?? type };
            }

            // Älteres Format: {"msg": {"type": …}}
            if (root.TryGetProperty("msg", out var msg) && msg.ValueKind == JsonValueKind.Object)
            {
                switch (Str(msg, "type"))
                {
                    case "agent_message": return new AgentEvent { Text = Str(msg, "message") };
                    case "mcp_tool_call_begin" when msg.TryGetProperty("invocation", out var inv):
                        stats.ToolCalls++;
                        return new AgentEvent { Tool = Str(inv, "tool"), ToolArguments = inv.TryGetProperty("arguments", out var ia) ? ia.GetRawText() : null };
                    case "exec_command_begin":
                        return new AgentEvent { Command = msg.TryGetProperty("command", out var cmd) ? cmd.ValueKind == JsonValueKind.Array ? string.Join(' ', cmd.EnumerateArray().Select(x => x.GetString())) : cmd.ToString() : null };
                    case "token_count" when msg.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object
                                           && info.TryGetProperty("total_token_usage", out var total):
                        // Summen über den ganzen Lauf
                        stats.PromptTokens = Long(total, "input_tokens");
                        stats.CompletionTokens = Long(total, "output_tokens");
                        stats.CachedTokens = Long(total, "cached_input_tokens");
                        stats.ModelCalls = Math.Max(stats.ModelCalls, 1);
                        return new AgentEvent { StatsChanged = true };
                    case "error": return new AgentEvent { Error = Str(msg, "message") };
                }
            }
            return new AgentEvent();
        }
    }

    private static bool TryParse(string line, out JsonDocument? doc)
    {
        doc = null;
        var t = line.TrimStart();
        if (!t.StartsWith('{')) return false;
        try { doc = JsonDocument.Parse(t); return doc.RootElement.ValueKind == JsonValueKind.Object; }
        catch (JsonException) { return false; }
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long Long(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;
}
