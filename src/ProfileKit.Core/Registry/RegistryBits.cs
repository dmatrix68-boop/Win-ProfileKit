namespace ProfileKit.Core.Registry;

/// <summary>Überträgt einzelne Bits eines Binär- oder Zahlenwerts (z. B. Schalter in <c>UserPreferencesMask</c>).</summary>
public static class RegistryBits
{
    /// <summary>Obergrenze für Bitnummern in Regeln.</summary>
    public const int MaxBits = 1024;

    /// <summary>
    /// Liefert den Zielwert, in dem nur die genannten Bits aus <paramref name="source"/> übernommen sind.
    /// Fehlt der Wert beim Ziel oder hat er einen anderen Typ, wird <paramref name="source"/> unverändert geliefert.
    /// </summary>
    public static RegistryValue Merge(RegistryValue source, RegistryValue? target, IReadOnlyCollection<int> bits)
    {
        if (target is null || target.Kind != source.Kind || bits.Count == 0) return source;

        switch (source.Kind)
        {
            case RegValueKind.DWord or RegValueKind.QWord:
            {
                var width = source.Kind == RegValueKind.DWord ? 32 : 64;
                long result = target.Number ?? 0, from = source.Number ?? 0;
                foreach (var bit in bits.Where(b => b >= 0 && b < width))
                {
                    var mask = 1L << bit;
                    result = (result & ~mask) | (from & mask);
                }
                if (source.Kind == RegValueKind.DWord) result &= 0xFFFF_FFFFL;
                return source with { Number = result };
            }
            case RegValueKind.Binary or RegValueKind.None:
            {
                var from = source.GetBytes();
                var result = target.GetBytes();
                foreach (var bit in bits.Where(b => b >= 0 && b / 8 < from.Length))
                {
                    var index = bit / 8;
                    if (index >= result.Length) Array.Resize(ref result, index + 1);
                    var mask = (byte)(1 << (bit % 8));
                    result[index] = (byte)((result[index] & ~mask) | (from[index] & mask));
                }
                return source with { Base64 = Convert.ToBase64String(result) };
            }
            default:
                return source;
        }
    }
}
