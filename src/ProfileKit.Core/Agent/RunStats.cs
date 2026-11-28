using System.Globalization;
using ProfileKit.Core.Text;

namespace ProfileKit.Core.Agent;

/// <summary>Token-Verbrauch eines Modellaufrufs, soweit die Schnittstelle ihn meldet.</summary>
public sealed record TokenUsage(long PromptTokens, long CompletionTokens, long CachedTokens = 0, decimal? Cost = null);

/// <summary>
/// Statistik eines KI-Laufs: Aufrufe, Token, Geschwindigkeit, Kosten. Was eine KI-Stufe nicht meldet, bleibt leer
/// und wird nicht angezeigt. Die Ausgabegeschwindigkeit ist Ausgabe-Token geteilt durch die gemessene Modellzeit –
/// bei Ollama also inklusive Einlesen des Kontexts (daher „≈“).
/// </summary>
public sealed class RunStats
{
    public int ModelCalls { get; set; }
    public int ToolCalls { get; set; }
    public long PromptTokens { get; set; }
    public long CompletionTokens { get; set; }
    public long CachedTokens { get; set; }
    public decimal? Cost { get; set; }
    /// <summary>Summe der Antwortzeiten des Modells.</summary>
    public TimeSpan ModelTime { get; set; }
    /// <summary>Gesamtdauer inkl. Werkzeuge; vom Aufrufer gesetzt.</summary>
    public TimeSpan WallTime { get; set; }
    /// <summary>Größter Kontext (Eingabe-Token) eines einzelnen Aufrufs.</summary>
    public long MaxContext { get; set; }
    /// <summary>Anzahl der zusammengefassten Läufe (Stapel).</summary>
    public int Runs { get; set; } = 1;

    public bool HasTokens => PromptTokens + CompletionTokens > 0;

    public double? OutputTokensPerSecond =>
        CompletionTokens > 0 && ModelTime.TotalSeconds > 0.05 ? CompletionTokens / ModelTime.TotalSeconds : null;

    public void AddCall(TokenUsage? usage, TimeSpan elapsed)
    {
        ModelCalls++;
        ModelTime += elapsed;
        if (usage is null) return;
        PromptTokens += usage.PromptTokens;
        CompletionTokens += usage.CompletionTokens;
        CachedTokens += usage.CachedTokens;
        MaxContext = Math.Max(MaxContext, usage.PromptTokens);
        if (usage.Cost is { } c) Cost = (Cost ?? 0) + c;
    }

    /// <summary>Summiert einen weiteren Lauf (Stapelmodus).</summary>
    public void Add(RunStats other)
    {
        ModelCalls += other.ModelCalls;
        ToolCalls += other.ToolCalls;
        PromptTokens += other.PromptTokens;
        CompletionTokens += other.CompletionTokens;
        CachedTokens += other.CachedTokens;
        ModelTime += other.ModelTime;
        WallTime += other.WallTime;
        MaxContext = Math.Max(MaxContext, other.MaxContext);
        if (other.Cost is { } c) Cost = (Cost ?? 0) + c;
        Runs += other.Runs;
    }

    private static CultureInfo Culture => CultureInfo.GetCultureInfo(Localizer.Language == "de" ? "de-DE" : "en-US");

    public static string N(long value) => value.ToString("N0", Culture);

    public static string Seconds(TimeSpan t) =>
        t.TotalSeconds < 60 ? t.TotalSeconds.ToString("0.0", Culture) + " s"
        : $"{(int)t.TotalMinutes}:{t.Seconds:00} min";

    public static string Rate(double perSecond) => perSecond.ToString(perSecond < 10 ? "0.0" : "0", Culture);

    /// <summary>Zeile nach einem Modellaufruf, z. B. „Schritt 3: 4.512 → 128 Token · ≈ 21 Token/s · 6,0 s“.</summary>
    public static string StepLine(int step, TokenUsage? usage, TimeSpan elapsed)
    {
        if (usage is null) return Localizer.T("stats-step-time", step, Seconds(elapsed));
        var rate = usage.CompletionTokens > 0 && elapsed.TotalSeconds > 0.05 ? usage.CompletionTokens / elapsed.TotalSeconds : (double?)null;
        return Localizer.T("stats-step", step, N(usage.PromptTokens), N(usage.CompletionTokens),
            rate is { } r ? Rate(r) : "–", Seconds(elapsed));
    }

    /// <summary>Kurztext für die Statuszeile der Oberfläche.</summary>
    public string StatusLine() =>
        Localizer.T("stats-status", ModelCalls, N(PromptTokens + CompletionTokens),
            OutputTokensPerSecond is { } r ? Rate(r) : "–");

    /// <summary>Zusammenfassung am Ende eines Laufs; nur, was bekannt ist.</summary>
    public IReadOnlyList<string> Summary(string title)
    {
        var lines = new List<string> { Localizer.T("stats-title", title) };
        if (Runs > 1) lines.Add(Localizer.T("stats-runs", Runs));
        if (ModelCalls > 0 || ToolCalls > 0) lines.Add(Localizer.T("stats-calls", ModelCalls, ToolCalls));
        if (HasTokens)
        {
            lines.Add(Localizer.T("stats-tokens", N(PromptTokens), N(CompletionTokens), N(PromptTokens + CompletionTokens))
                      + (CachedTokens > 0 ? " " + Localizer.T("stats-cached", N(CachedTokens)) : string.Empty));
            if (MaxContext > 0) lines.Add(Localizer.T("stats-context", N(MaxContext)));
        }
        var speed = new List<string>();
        if (OutputTokensPerSecond is { } rate) speed.Add(Localizer.T("stats-rate", Rate(rate)));
        if (ModelTime > TimeSpan.Zero) speed.Add(Localizer.T("stats-modeltime", Seconds(ModelTime)));
        if (WallTime > TimeSpan.Zero) speed.Add(Localizer.T("stats-walltime", Seconds(WallTime)));
        if (speed.Count > 0) lines.Add("  " + string.Join(" · ", speed));
        if (Cost is { } cost) lines.Add(Localizer.T("stats-cost", cost.ToString(cost < 0.01m ? "0.0000" : "0.00", Culture)));
        return lines;
    }
}
