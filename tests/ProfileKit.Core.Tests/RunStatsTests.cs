using System.Text.Json;
using ProfileKit.Core.Agent;

namespace ProfileKit.Core.Tests;

public class RunStatsTests
{
    [Fact]
    public void Usage_is_read_from_openai_compatible_response()
    {
        var response = OpenAiCompatibleChatClient.ParseResponse("""
            {"choices":[{"message":{"content":"ok"},"finish_reason":"stop"}],
             "usage":{"prompt_tokens":1200,"completion_tokens":80,"total_tokens":1280,
                      "prompt_tokens_details":{"cached_tokens":1000},"cost":0.00042}}
            """);
        Assert.Equal(new TokenUsage(1200, 80, 1000, 0.00042m), response.Usage);

        // Ollama ohne usage bzw. ohne Details
        Assert.Null(OpenAiCompatibleChatClient.ParseResponse("""{"choices":[{"message":{"content":"x"}}]}""").Usage);
        Assert.Equal(new TokenUsage(10, 5), OpenAiCompatibleChatClient.ParseResponse(
            """{"choices":[{"message":{"content":"x"}}],"usage":{"prompt_tokens":10,"completion_tokens":5}}""").Usage);
    }

    [Fact]
    public void Stats_sum_calls_and_compute_output_rate()
    {
        var stats = new RunStats();
        stats.AddCall(new TokenUsage(1000, 50), TimeSpan.FromSeconds(2));
        stats.AddCall(new TokenUsage(3000, 150, Cost: 0.01m), TimeSpan.FromSeconds(8));
        stats.AddCall(null, TimeSpan.FromSeconds(1));
        Assert.Equal((3, 4000L, 200L, 3000L), (stats.ModelCalls, stats.PromptTokens, stats.CompletionTokens, stats.MaxContext));
        Assert.Equal(200 / 11.0, stats.OutputTokensPerSecond!.Value, 3);
        Assert.Equal(0.01m, stats.Cost);

        var total = new RunStats { Runs = 0 };
        total.Add(stats);
        total.Add(stats);
        Assert.Equal((2, 400L, 0.02m), (total.Runs, total.CompletionTokens, total.Cost));
    }

    [Fact]
    public void Summary_shows_only_what_is_known()
    {
        // sprachunabhängig prüfen – die Sprache ist global und andere Tests laufen parallel
        var timeOnly = new RunStats { WallTime = TimeSpan.FromSeconds(42) };
        var lines = timeOnly.Summary("copilot");
        Assert.Equal(2, lines.Count);   // Titel + Dauer, keine Token-Zeile
        Assert.Contains(RunStats.Seconds(TimeSpan.FromSeconds(42)), lines[1]);

        var full = new RunStats();
        full.AddCall(new TokenUsage(12345, 678, Cost: 0.0123m), TimeSpan.FromSeconds(10));
        var text = string.Join("\n", full.Summary("openrouter · x/y"));
        Assert.Contains(RunStats.N(12345), text);
        Assert.Contains(RunStats.Rate(67.8), text);
        Assert.Contains("USD", text);
        Assert.Contains(RunStats.Rate(6.8), RunStats.StepLine(1, new TokenUsage(100, 34), TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void Claude_stream_json_yields_tools_text_and_final_totals()
    {
        var stats = new RunStats();
        var state = new AgentCliOutput.ClaudeState();
        Assert.Null(AgentCliOutput.ParseClaude("kein json", stats, state));
        Assert.NotNull(AgentCliOutput.ParseClaude("""{"type":"system","subtype":"init"}""", stats, state));

        var tool = AgentCliOutput.ParseClaude("""
            {"type":"assistant","message":{"id":"m1","content":[{"type":"tool_use","name":"mcp__win-profilekit__list_directory","input":{"path":"%APPDATA%\\X"}}],
             "usage":{"input_tokens":5,"cache_creation_input_tokens":2000,"cache_read_input_tokens":0,"output_tokens":40}}}
            """, stats, state)!;
        Assert.Equal("list_directory", tool.Tool);
        Assert.Contains("APPDATA", tool.ToolArguments);
        Assert.True(tool.StatsChanged);
        // gleiche Nachricht, weiterer Block: nicht doppelt zählen
        AgentCliOutput.ParseClaude("""{"type":"assistant","message":{"id":"m1","content":[{"type":"text","text":"Hallo"}],"usage":{"input_tokens":5,"output_tokens":40}}}""", stats, state);
        Assert.Equal((1, 2005L, 1), (stats.ModelCalls, stats.PromptTokens, stats.ToolCalls));

        var final = AgentCliOutput.ParseClaude("""
            {"type":"result","subtype":"success","is_error":false,"duration_ms":61000,"duration_api_ms":45000,"num_turns":7,
             "result":"fertig","total_cost_usd":0.1234,"usage":{"input_tokens":20,"cache_creation_input_tokens":3000,"cache_read_input_tokens":9000,"output_tokens":900}}
            """, stats, state)!;
        Assert.True(final.Final);
        Assert.Null(final.Error);
        Assert.Equal((7, 12020L, 9000L, 900L, 0.1234m), (stats.ModelCalls, stats.PromptTokens, stats.CachedTokens, stats.CompletionTokens, stats.Cost));
        Assert.Equal(20.0, stats.OutputTokensPerSecond!.Value, 3);
        Assert.Equal(TimeSpan.FromSeconds(61), stats.WallTime);
    }

    [Fact]
    public void Codex_json_both_formats()
    {
        var stats = new RunStats();
        var call = AgentCliOutput.ParseCodex("""{"type":"item.started","item":{"id":"i1","type":"mcp_tool_call","server":"win-profilekit","tool":"read_file","arguments":{"path":"x"}}}""", stats)!;
        Assert.Equal("read_file", call.Tool);
        Assert.Equal("Vorschlag", AgentCliOutput.ParseCodex("""{"type":"item.completed","item":{"type":"agent_message","text":"Vorschlag"}}""", stats)!.Text);
        Assert.Equal("dir", AgentCliOutput.ParseCodex("""{"type":"item.started","item":{"type":"command_execution","command":"dir"}}""", stats)!.Command);
        AgentCliOutput.ParseCodex("""{"type":"turn.completed","usage":{"input_tokens":5000,"cached_input_tokens":4000,"output_tokens":300}}""", stats);
        Assert.Equal((1, 5000L, 4000L, 300L, 1), (stats.ModelCalls, stats.PromptTokens, stats.CachedTokens, stats.CompletionTokens, stats.ToolCalls));
        Assert.Equal("kaputt", AgentCliOutput.ParseCodex("""{"type":"turn.failed","error":{"message":"kaputt"}}""", stats)!.Error);

        var old = new RunStats();
        Assert.Equal("t", AgentCliOutput.ParseCodex("""{"id":"0","msg":{"type":"mcp_tool_call_begin","invocation":{"server":"s","tool":"t","arguments":{}}}}""", old)!.Tool);
        AgentCliOutput.ParseCodex("""{"id":"0","msg":{"type":"token_count","info":{"total_token_usage":{"input_tokens":10,"cached_input_tokens":0,"output_tokens":3}}}}""", old);
        Assert.Equal((10L, 3L), (old.PromptTokens, old.CompletionTokens));
        Assert.Null(AgentCliOutput.ParseCodex("Reading prompt from stdin...", old));
    }
}

public class OllamaTimeoutTests
{
    private sealed class SlowHandler(TimeSpan delay) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(delay, ct);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""{"choices":[{"message":{"content":"ok"}}],"usage":{"prompt_tokens":1,"completion_tokens":1}}"""),
            };
        }
    }

    [Fact]
    public void Setting_defaults_and_unlimited()
    {
        Assert.Equal(TimeSpan.FromSeconds(300), new AiSettings().OllamaTimeout);
        Assert.Null(new AiSettings { OllamaTimeoutSeconds = 0 }.OllamaTimeout);
        Assert.Equal(TimeSpan.FromSeconds(AiSettings.MaxOllamaTimeoutSeconds), new AiSettings { OllamaTimeoutSeconds = 999_999 }.OllamaTimeout);
        // ältere ai.json ohne den Wert
        Assert.Equal(300, JsonSerializer.Deserialize<AiSettings>("""{"provider":"ollama"}""", ProfileKit.Core.Packaging.Json.Options)!.OllamaTimeoutSeconds);
    }

    [Fact]
    public async Task Slow_answer_raises_timeout_with_hint()
    {
        using var http = new HttpClient(new SlowHandler(TimeSpan.FromSeconds(5))) { Timeout = Timeout.InfiniteTimeSpan };
        var client = OpenAiCompatibleChatClient.ForOllama(http, null, "m", TimeSpan.FromMilliseconds(100));
        var ex = await Assert.ThrowsAsync<TimeoutException>(() => client.CompleteAsync([ChatMessage.User("x")], [], CancellationToken.None));
        Assert.Contains("ollama:m", ex.Message);

        using var fast = new HttpClient(new SlowHandler(TimeSpan.Zero));
        var ok = await OpenAiCompatibleChatClient.ForOllama(fast, null, "m", TimeSpan.FromSeconds(5)).CompleteAsync([ChatMessage.User("x")], [], CancellationToken.None);
        Assert.Equal("ok", ok.Content);
    }
}
