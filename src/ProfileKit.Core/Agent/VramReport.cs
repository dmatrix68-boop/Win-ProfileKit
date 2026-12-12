using System.Globalization;
using static ProfileKit.Core.Text.Localizer;

namespace ProfileKit.Core.Agent;

/// <summary>Grafikspeicher, den ein Prozess auf der Grafikkarte belegt.</summary>
public sealed record GpuProcessMemory(int ProcessId, string Name, long DedicatedBytes);

/// <summary>
/// Momentaufnahme des Grafikspeichers der größten Grafikkarte, nur zur Anzeige: profilekit beendet keine Programme.
/// Ein lokales Modell, das nicht ganz in den Grafikspeicher passt, legt Teile in den Arbeitsspeicher und wird
/// deutlich langsamer; belegen andere Programme später Grafikspeicher, lagert Windows zusätzlich aus.
/// </summary>
public sealed record VramReport(string AdapterName, long TotalBytes, long UsedBytes, IReadOnlyList<GpuProcessMemory> Processes)
{
    /// <summary>Ab dieser Größe wird ein anderes Programm als Verbraucher genannt.</summary>
    public const long ConsumerThreshold = 512L * 1024 * 1024;

    /// <summary>Ab dieser Summe fremder Verbraucher gibt es einen Hinweis statt nur einer Angabe.</summary>
    public const long WarningThreshold = 1024L * 1024 * 1024;

    /// <summary>Ollama selbst – zählt nicht als fremder Verbraucher.</summary>
    public static readonly string[] OllamaProcesses = ["ollama", "ollama app", "llama-server", "ollama_llama_server"];

    /// <summary>Teile von Windows, die man nicht sinnvoll schließen kann.</summary>
    public static readonly string[] SystemProcesses = ["dwm", "csrss", "winlogon", "explorer", "svchost", "System", "Idle"];

    public long FreeBytes => Math.Max(0, TotalBytes - UsedBytes);

    /// <summary>Was Ollama selbst gerade belegt (geladenes Modell).</summary>
    public long OllamaBytes => Processes.Where(p => IsOneOf(p.Name, OllamaProcesses)).Sum(p => p.DedicatedBytes);

    /// <summary>Andere Programme mit nennenswertem Verbrauch, größte zuerst – ohne Ollama und ohne Windows-Bestandteile.</summary>
    public IReadOnlyList<GpuProcessMemory> Consumers() =>
        Processes.Where(p => p.DedicatedBytes >= ConsumerThreshold && !IsOneOf(p.Name, OllamaProcesses) && !IsOneOf(p.Name, SystemProcesses))
                 .OrderByDescending(p => p.DedicatedBytes)
                 .ToList();

    public bool NeedsWarning => Consumers().Sum(p => p.DedicatedBytes) >= WarningThreshold;

    /// <summary>Zeilen für Konsole und Protokoll der Oberfläche.</summary>
    public IEnumerable<string> Lines()
    {
        yield return T("vram-summary", AdapterName, Gib(UsedBytes), Gib(TotalBytes), Gib(FreeBytes));
        if (OllamaBytes >= 100L * 1024 * 1024) yield return T("vram-ollama", Gib(OllamaBytes));
        var consumers = Consumers();
        if (consumers.Count == 0) yield break;
        var list = string.Join(", ", consumers.Take(5).Select(p => $"{p.Name} {Gib(p.DedicatedBytes)}"));
        yield return T(NeedsWarning ? "vram-warning" : "vram-consumers", list);
    }

    public static string Gib(long bytes) =>
        (bytes / 1024d / 1024d / 1024d).ToString("0.0", CultureInfo.GetCultureInfo(Language == "de" ? "de-DE" : "en-US")) + " GiB";

    private static bool IsOneOf(string name, string[] names) => names.Any(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
}
