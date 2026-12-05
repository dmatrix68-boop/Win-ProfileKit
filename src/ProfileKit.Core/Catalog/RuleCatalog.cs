using ProfileKit.Core.Model;
using ProfileKit.Core.Packaging;
using ProfileKit.Core.Paths;
using ProfileKit.Core.Registry;

namespace ProfileKit.Core.Catalog;

/// <summary>Regelkatalog: JSON-Dateien je Modul, rekursiv aus einem oder mehreren Ordnern.</summary>
public sealed class RuleCatalog
{
    private readonly Dictionary<string, ModuleRule> _byId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<ModuleRule> Rules => _byId.Values;

    public List<string> LoadErrors { get; } = [];

    /// <summary>Lädt alle Regeln; spätere Ordner überschreiben frühere (eigene Regeln vor Katalog).</summary>
    public static RuleCatalog Load(params string[] directories)
    {
        var catalog = new RuleCatalog();
        foreach (var dir in directories.Where(Directory.Exists))
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.json", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var rule = Json.Read<ModuleRule>(file);
                    Validate(rule);
                    catalog._byId[rule.Id] = rule;
                    catalog._files[rule.Id] = file;
                }
                catch (Exception ex) when (ex is System.Text.Json.JsonException or FormatException or ArgumentException or InvalidDataException)
                {
                    catalog.LoadErrors.Add($"{file}: {ex.Message}");
                }
            }
        }
        return catalog;
    }

    public ModuleRule? Find(string id) => _byId.GetValueOrDefault(id);

    /// <summary>Datei, aus der die geltende Regel stammt (bei gleicher ID die aus dem späteren Ordner).</summary>
    public string? FileOf(string id) => _files.GetValueOrDefault(id);

    public ModuleRule? FindByWingetId(string wingetId) =>
        _byId.Values.FirstOrDefault(r => string.Equals(r.WingetId, wingetId, StringComparison.OrdinalIgnoreCase));

    /// <summary>Prüft eine Regel auf formale Fehler. Wirft bei Verstößen.</summary>
    public static void Validate(ModuleRule rule)
    {
        ProfilePackage.ValidateId(rule.Id);
        if (string.IsNullOrWhiteSpace(rule.DisplayName)) throw new FormatException($"{rule.Id}: displayName fehlt.");
        foreach (var f in rule.Files) PathTokens.Parse(f.Path);
        foreach (var r in rule.Registry)
        {
            RegistryPath.Split(r.Key);
            if (r.Bits is not { Count: > 0 }) continue;
            if (r.Values.Count != 1) throw new FormatException($"{rule.Id}: bits für '{r.Key}' erfordert genau einen Wert in values.");
            if (r.Bits.Any(b => b is < 0 or >= RegistryBits.MaxBits))
                throw new FormatException($"{rule.Id}: bits für '{r.Key}' außerhalb 0–{RegistryBits.MaxBits - 1}.");
        }
        foreach (var e in rule.Excludes) _ = new Glob(e);
        foreach (var r in rule.Redact)
        {
            if (string.IsNullOrWhiteSpace(r.File)) throw new FormatException($"{rule.Id}: redact.file fehlt.");
            _ = new Glob(r.File);
            if (r.Json.Count + r.Ini.Count + r.Xml.Count == 0) throw new FormatException($"{rule.Id}: redact für '{r.File}' nennt keine Schlüssel.");
            foreach (var x in r.Xml)
            {
                try { System.Xml.XPath.XPathExpression.Compile(x); }
                catch (System.Xml.XPath.XPathException ex) { throw new FormatException($"{rule.Id}: ungültiger XPath '{x}': {ex.Message}"); }
            }
        }
    }
}
