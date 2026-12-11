using System.Text.Json.Serialization;

namespace ProfileKit.Core.Model;

/// <summary>Beschreibt, von welchem Benutzer und Rechner ein Profil erfasst wurde.</summary>
public sealed record SourceInfo
{
    public required string Machine { get; init; }
    public required string UserName { get; init; }
    public string? Sid { get; init; }

    /// <summary>Absoluter Profilpfad der Quelle – Grundlage für das Umschreiben von Inhalten.</summary>
    public required string ProfilePath { get; init; }

    /// <summary>Gleicher Benutzer auf demselben Rechner (Profilpfad, Rechner und Name, ohne Groß-/Kleinschreibung).</summary>
    public bool SameAs(SourceInfo other) =>
        string.Equals(ProfilePath, other.ProfilePath, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Machine, other.Machine, StringComparison.OrdinalIgnoreCase)
        && string.Equals(UserName, other.UserName, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Eintrag in der Modulliste des Manifests.</summary>
public sealed record ModuleEntry
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public string? WingetId { get; init; }
    public string? Version { get; init; }
    public int FileCount { get; init; }
    public long TotalBytes { get; init; }
    public int RegistryValueCount { get; init; }
    public bool ContainsKeyfiles { get; init; }

    /// <summary>Beim Erfassen entfernte Einträge (Zugangsdaten), siehe <see cref="ModuleRule.Redact"/>.</summary>
    public int RedactedEntries { get; init; }

    /// <summary>
    /// Quelle dieses Moduls, wenn sie von <see cref="ProfileManifest.Source"/> abweicht (zusammengeführte Profile).
    /// Beim Anwenden werden die Pfade dann von diesem Profilpfad umgeschrieben.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SourceInfo? Source { get; init; }
}

/// <summary>Inhalt von <c>profile.json</c>.</summary>
public sealed record ProfileManifest
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public required string Name { get; init; }
    public string? Description { get; init; }
    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>Letzte Änderung im Profil-Editor (Module gelöscht oder neu erfasst); null = seit dem Erfassen unverändert.</summary>
    public DateTimeOffset? UpdatedUtc { get; init; }
    public string? ToolVersion { get; init; }
    public required SourceInfo Source { get; init; }
    public List<ModuleEntry> Modules { get; init; } = [];

    [JsonIgnore]
    public bool ContainsKeyfiles => Modules.Any(m => m.ContainsKeyfiles);

    /// <summary>Quelle eines Moduls: eigene (bei zusammengeführten Profilen) oder die des Profils.</summary>
    public SourceInfo SourceOf(ModuleEntry module) => module.Source ?? Source;
}
