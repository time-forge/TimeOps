using System.Globalization;

namespace TimeOps.Kubernetes.Resources;

/// <summary>Kubernetes resource quantities (<c>250m</c>, <c>2</c>, <c>128Mi</c>, <c>1e9</c>, <c>1500000n</c>) as numbers.</summary>
public static class Quantities
{
    private static readonly (string Suffix, decimal Factor)[] Suffixes =
    [
        ("Ki", 1024m), ("Mi", 1024m * 1024), ("Gi", 1024m * 1024 * 1024), ("Ti", 1024m * 1024 * 1024 * 1024),
        ("Pi", 1024m * 1024 * 1024 * 1024 * 1024), ("Ei", 1024m * 1024 * 1024 * 1024 * 1024 * 1024),
        ("n", 0.000000001m), ("u", 0.000001m), ("m", 0.001m), ("k", 1000m), ("M", 1000_000m), ("G", 1000_000_000m),
        ("T", 1000_000_000_000m), ("P", 1000_000_000_000_000m), ("E", 1000_000_000_000_000_000m),
    ];

    /// <summary>The quantity in base units (cores, bytes), or null when it cannot be read.</summary>
    public static decimal? Parse(string? quantity)
    {
        if (string.IsNullOrWhiteSpace(quantity)) return null;
        var text = quantity.Trim();
        foreach (var (suffix, factor) in Suffixes)
            if (text.EndsWith(suffix, StringComparison.Ordinal)
                && decimal.TryParse(text[..^suffix.Length], NumberStyles.Float, CultureInfo.InvariantCulture, out var scaled))
                return scaled * factor;
        return decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var plain) ? plain : null;
    }

    public static long? Millicores(string? quantity) => Parse(quantity) is { } cores ? (long)Math.Ceiling(cores * 1000) : null;

    public static long? Bytes(string? quantity) => Parse(quantity) is { } bytes ? (long)Math.Ceiling(bytes) : null;
}
