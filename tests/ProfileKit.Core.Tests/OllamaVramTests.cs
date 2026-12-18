using ProfileKit.Core.Agent;

namespace ProfileKit.Core.Tests;

public class OllamaVramTests
{
    private const long MiB = 1024L * 1024;
    private const long GiB = 1024 * MiB;

    [Fact]
    public void Loaded_models_are_read_from_api_ps()
    {
        var models = OllamaControl.ParseLoaded("""
            {"models":[{"name":"qwen4-profilekit:latest","model":"qwen4-profilekit:latest","size":36000000000,
                        "size_vram":21000000000,"expires_at":"2026-12-12T15:04:05.123+01:00"}]}
            """);
        var m = Assert.Single(models);
        Assert.Equal("qwen4-profilekit:latest", m.Name);
        Assert.Equal(36_000_000_000, m.SizeBytes);
        Assert.Equal(21_000_000_000, m.VramBytes);
        Assert.Equal(new DateTimeOffset(2026, 12, 12, 14, 4, 5, 123, TimeSpan.Zero), m.ExpiresAt!.Value.ToUniversalTime());

        Assert.Empty(OllamaControl.ParseLoaded("""{"models":[]}"""));
        Assert.Empty(OllamaControl.ParseLoaded("{}"));
        // ältere Antworten nur mit "model"
        Assert.Equal("llama3:8b", Assert.Single(OllamaControl.ParseLoaded("""{"models":[{"model":"llama3:8b","size":1}]}""")).Name);
    }

    [Fact]
    public void Unload_request_sets_keep_alive_zero_and_generates_nothing()
    {
        var body = OllamaControl.BuildUnloadRequest("qwen4:35b-a3b");
        Assert.Equal("qwen4:35b-a3b", (string?)body["model"]);
        Assert.Equal(0, (int)body["keep_alive"]!);
        Assert.Null(body["prompt"]);
        Assert.Null(body["messages"]);
    }

    [Fact]
    public void Unload_after_run_is_on_by_default_also_for_old_settings_files()
    {
        Assert.True(new AiSettings().OllamaUnloadAfterRun);
        var dir = Directory.CreateTempSubdirectory("pk-ai-");
        try
        {
            var path = Path.Combine(dir.FullName, "ai.json");
            File.WriteAllText(path, """{"provider":"ollama","ollamaModel":"qwen4-profilekit"}""");
            Assert.True(AiSettings.Load(path).OllamaUnloadAfterRun);

            (AiSettings.Load(path) with { OllamaUnloadAfterRun = false }).Save(path);
            Assert.False(AiSettings.Load(path).OllamaUnloadAfterRun);
        }
        finally { dir.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("http://localhost:11434", true)]
    [InlineData("http://127.0.0.1:11434/", true)]
    [InlineData("http://[::1]:11434", true)]
    [InlineData("http://LOCALHOST:8080", true)]
    [InlineData("http://192.168.1.20:11434", false)]
    [InlineData("http://gpu-server:11434", false)]
    [InlineData("kein url", false)]
    public void Only_local_addresses_can_be_started(string? url, bool local) =>
        Assert.Equal(local, OllamaControl.IsLocal(url));

    [Fact]
    public void Ollama_host_is_only_set_for_a_different_local_port()
    {
        Assert.Null(OllamaControl.ServeHostFor(null));
        Assert.Null(OllamaControl.ServeHostFor("http://localhost:11434"));
        Assert.Equal("127.0.0.1:11500", OllamaControl.ServeHostFor("http://localhost:11500"));
        Assert.Null(OllamaControl.ServeHostFor("http://gpu-server:11500"));
    }

    [Fact]
    public void Auto_start_is_off_by_default_and_saved()
    {
        Assert.False(new AiSettings().OllamaAutoStart);
        var dir = Directory.CreateTempSubdirectory("pk-ai-");
        try
        {
            var path = Path.Combine(dir.FullName, "ai.json");
            File.WriteAllText(path, """{"provider":"ollama"}""");
            Assert.False(AiSettings.Load(path).OllamaAutoStart);
            (AiSettings.Load(path) with { OllamaAutoStart = true }).Save(path);
            Assert.True(AiSettings.Load(path).OllamaAutoStart);
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public async Task Unreachable_server_is_reported_as_not_reachable()
    {
        using var http = new HttpClient();
        // Port 1 ist praktisch nie belegt – die Verbindung wird sofort abgewiesen
        Assert.False(await OllamaControl.IsReachableAsync(http, "http://127.0.0.1:1", TimeSpan.FromSeconds(2), CancellationToken.None));
    }

    private static VramReport Report(params GpuProcessMemory[] processes) =>
        new("RTX 4090", 24 * GiB, processes.Sum(p => p.DedicatedBytes), processes);

    [Fact]
    public void Consumers_leave_out_ollama_windows_and_small_programs()
    {
        var r = Report(
            new(1, "ollama", 300 * MiB),
            new(2, "llama-server", 20 * GiB),
            new(3, "dwm", 1600 * MiB),
            new(4, "profilekit-gui", 3200 * MiB),
            new(5, "NVIDIA Overlay", 296 * MiB),
            new(6, "ComfyUI", 6 * GiB));

        Assert.Equal(["ComfyUI", "profilekit-gui"], r.Consumers().Select(p => p.Name));
        Assert.True(r.NeedsWarning);
        Assert.Equal(20 * GiB + 300 * MiB, r.OllamaBytes);
    }

    [Fact]
    public void Only_windows_and_ollama_give_no_warning()
    {
        var r = Report(new(1, "dwm", 1600 * MiB), new(2, "csrss", 100 * MiB), new(3, "ollama", 20 * GiB));
        Assert.Empty(r.Consumers());
        Assert.False(r.NeedsWarning);
        var lines = r.Lines().ToList();
        Assert.Equal(2, lines.Count);   // Zusammenfassung und Anteil von Ollama
        Assert.Contains("RTX 4090", lines[0]);
        Assert.Contains(VramReport.Gib(24 * GiB), lines[0]);
    }

    [Fact]
    public void A_single_mid_sized_program_is_named_without_warning()
    {
        var r = Report(new GpuProcessMemory(7, "msedgewebview2", 700 * MiB));
        Assert.False(r.NeedsWarning);
        var lines = r.Lines().ToList();
        Assert.Equal(2, lines.Count);   // ohne Ollama-Zeile (nichts geladen)
        Assert.Contains("msedgewebview2 " + VramReport.Gib(700 * MiB), lines[1]);
    }

    [Fact]
    public void Free_memory_is_never_negative()
    {
        var r = new VramReport("GPU", 8 * GiB, 9 * GiB, []);
        Assert.Equal(0, r.FreeBytes);
    }
}
