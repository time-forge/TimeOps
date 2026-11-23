using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace TimeOps.Kubernetes.Charts;

public sealed record ChartMaintainer(string Name, string? Email, string? Url);

/// <summary>One published version of a chart, as a Helm repository's <c>index.yaml</c> lists it.</summary>
public sealed record ChartVersionInfo(
    string Version,
    string? AppVersion,
    string? Description,
    string? Created,
    bool Deprecated,
    string? KubeVersion,
    string? Home,
    string? Icon,
    IReadOnlyList<string> Sources,
    IReadOnlyList<string> Keywords,
    IReadOnlyList<ChartMaintainer> Maintainers,
    IReadOnlyList<string> Urls)
{
    /// <summary>A SemVer pre-release (<c>1.2.0-rc.1</c>): hidden by default, never "latest".</summary>
    public bool Prerelease => ChartVersions.IsPrerelease(Version);
}

/// <summary>A chart of a repository with every version, newest first (SemVer order).</summary>
public sealed record ChartEntry(string Name, IReadOnlyList<ChartVersionInfo> Versions)
{
    /// <summary>The newest stable version; the newest of all when only pre-releases exist.</summary>
    public ChartVersionInfo Latest => Versions.FirstOrDefault(v => !v.Prerelease) ?? Versions[0];
}

/// <summary>A malformed <c>index.yaml</c>; the message names no content.</summary>
public sealed class ChartIndexException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Parses a Helm repository <c>index.yaml</c> (<c>entries: { name: [ version, … ] }</c>).</summary>
public static class ChartIndex
{
    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    /// <summary>Charts sorted by name, versions newest first; entries without a version are skipped.</summary>
    /// <exception cref="ChartIndexException">Not YAML, or no <c>entries</c> map.</exception>
    public static IReadOnlyList<ChartEntry> Parse(string yaml)
    {
        using var reader = new StringReader(yaml);
        return Parse(reader);
    }

    /// <inheritdoc cref="Parse(string)"/>
    public static IReadOnlyList<ChartEntry> Parse(TextReader yaml)
    {
        IndexFile? file;
        try
        {
            file = Deserializer.Deserialize<IndexFile?>(yaml);
        }
        catch (YamlDotNet.Core.YamlException error)
        {
            throw new ChartIndexException("The repository's index.yaml is not valid YAML.", error);
        }
        if (file?.Entries is null) throw new ChartIndexException("The repository's index.yaml has no chart entries.");

        return [.. file.Entries
            .Select(e => new ChartEntry(e.Key, [.. (e.Value ?? [])
                .Where(v => !string.IsNullOrWhiteSpace(v.Version))
                .Select(v => new ChartVersionInfo(v.Version!, v.AppVersion, v.Description, v.Created, v.Deprecated, v.KubeVersion,
                    v.Home, v.Icon, v.Sources ?? [], v.Keywords ?? [],
                    [.. (v.Maintainers ?? []).Where(m => !string.IsNullOrWhiteSpace(m.Name)).Select(m => new ChartMaintainer(m.Name!, m.Email, m.Url))],
                    v.Urls ?? []))
                .OrderByDescending(v => v.Version, ChartVersions.Comparer)]))
            .Where(e => e.Versions.Count > 0)
            .OrderBy(e => e.Name, StringComparer.Ordinal)];
    }

    private sealed class IndexFile
    {
        public Dictionary<string, List<VersionDoc>?>? Entries { get; set; }
    }

    private sealed class VersionDoc
    {
        public string? Version { get; set; }
        public string? AppVersion { get; set; }
        public string? Description { get; set; }
        public string? Created { get; set; }
        public bool Deprecated { get; set; }
        public string? KubeVersion { get; set; }
        public string? Home { get; set; }
        public string? Icon { get; set; }
        public List<string>? Sources { get; set; }
        public List<string>? Keywords { get; set; }
        public List<MaintainerDoc>? Maintainers { get; set; }
        public List<string>? Urls { get; set; }
    }

    private sealed class MaintainerDoc
    {
        public string? Name { get; set; }
        public string? Email { get; set; }
        public string? Url { get; set; }
    }
}

/// <summary>SemVer ordering of chart versions (a leading <c>v</c> allowed); unparsable versions sort last, by text.</summary>
public static class ChartVersions
{
    private const char PrereleaseSeparator = '-';
    private const char BuildSeparator = '+';
    private const char Dot = '.';
    private const char VersionPrefix = 'v';

    public static readonly IComparer<string> Comparer = Comparer<string>.Create(Compare);

    public static bool IsPrerelease(string version)
    {
        var core = version.Split(BuildSeparator)[0];
        return core.Contains(PrereleaseSeparator, StringComparison.Ordinal);
    }

    public static int Compare(string? a, string? b)
    {
        var (pa, ra) = Parse(a);
        var (pb, rb) = Parse(b);
        if (pa is null || pb is null)
            return pa is null && pb is null ? string.CompareOrdinal(a, b) : pa is null ? -1 : 1;
        for (var i = 0; i < 3; i++)
            if (pa[i] != pb[i]) return pa[i].CompareTo(pb[i]);
        // A release ranks above its pre-releases; pre-releases compare by identifiers.
        if (ra is null || rb is null) return ra is null ? (rb is null ? 0 : 1) : -1;
        return ComparePrerelease(ra, rb);
    }

    private static (long[]? Parts, string? Prerelease) Parse(string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) return (null, null);
        var text = version.Trim().TrimStart(VersionPrefix).Split(BuildSeparator)[0];
        var dash = text.IndexOf(PrereleaseSeparator);
        var core = dash < 0 ? text : text[..dash];
        var pre = dash < 0 ? null : text[(dash + 1)..];
        var pieces = core.Split(Dot);
        if (pieces.Length is < 1 or > 3) return (null, null);
        var parts = new long[3];
        for (var i = 0; i < pieces.Length; i++)
            if (!long.TryParse(pieces[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out parts[i]))
                return (null, null);
        return (parts, pre);
    }

    private static int ComparePrerelease(string a, string b)
    {
        var x = a.Split(Dot);
        var y = b.Split(Dot);
        for (var i = 0; i < Math.Min(x.Length, y.Length); i++)
        {
            var xn = long.TryParse(x[i], out var xi);
            var yn = long.TryParse(y[i], out var yi);
            var order = xn && yn ? xi.CompareTo(yi) : xn ? -1 : yn ? 1 : string.CompareOrdinal(x[i], y[i]);
            if (order != 0) return order;
        }
        return x.Length.CompareTo(y.Length);
    }
}
