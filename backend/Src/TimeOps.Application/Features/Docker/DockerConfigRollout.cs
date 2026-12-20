using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using TimeOps.Docker;
using TimeOps.Kubernetes.Manifests;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace TimeOps.Application.Features.Docker;

/// <summary>
/// Compose recreates a service when its own definition changes, but not when the inline <c>content:</c> of a config it uses
/// does (checked with Compose 2.32): the container would keep the old variable or secret. The compose file written to the
/// host therefore gets <see cref="Label"/> on each service using such a config, a checksum that changes with the value (what
/// <see cref="TimeOps.Kubernetes.Secrets.RolloutStamp"/> does on a cluster). The user's saved file is never changed.
/// </summary>
public static partial class DockerConfigRollout
{
    public const string Label = "io.timeops.values-checksum";

    private const string ServicesKey = "services";
    private const string ConfigsKey = "configs";
    private const string ContentKey = "content";
    private const string SourceKey = "source";
    private const string LabelsKey = "labels";
    private const string MergeKey = "<<";

    /// <summary>The compose variables of workspace secrets and variables, as <see cref="DockerSecrets.HostCompose"/> writes them.</summary>
    [GeneratedRegex("(?:" + ComposeEnvFile.SecretPrefix + "|" + ComposeEnvFile.VariablePrefix + ")[A-Z0-9_]+")]
    private static partial Regex ComposeVariable();

    /// <param name="compose">The host's compose file (references already replaced).</param>
    /// <param name="stamps">
    /// Compose variable → text that changes with its value. A secret gives its id and version, never the value: the label is
    /// readable by everyone who can inspect the container.
    /// </param>
    /// <returns><paramref name="compose"/> itself when no service uses a config holding one of them.</returns>
    public static string Stamp(string compose, IReadOnlyDictionary<string, string> stamps)
    {
        if (stamps.Count == 0 || !compose.Contains(ConfigsKey, StringComparison.Ordinal)) return compose;
        var stream = YamlLimits.Load(compose);
        var stamped = false;
        foreach (var root in stream.Documents.Select(d => d.RootNode).OfType<YamlMappingNode>())
        {
            if (Find(root, ConfigsKey) is not YamlMappingNode configs || Find(root, ServicesKey) is not YamlMappingNode services) continue;
            var used = configs.Children.ToDictionary(c => Text(c.Key) ?? "", c => Used(c.Value, stamps), StringComparer.Ordinal);
            // A service repeated through an alias is one node: stamped once.
            foreach (var service in services.Children.Values.OfType<YamlMappingNode>().Distinct(ReferenceEqualityComparer.Instance).Cast<YamlMappingNode>())
            {
                var names = new SortedSet<string>(ConfigNames(service).SelectMany(n => used.GetValueOrDefault(n) ?? []), StringComparer.Ordinal);
                if (names.Count == 0) continue;
                AddLabel(service, Checksum(names, stamps));
                stamped = true;
            }
        }
        if (!stamped) return compose;
        using var writer = new StringWriter();
        stream.Save(writer, assignAnchors: false);
        return writer.ToString();
    }

    private static string[] Used(YamlNode config, IReadOnlyDictionary<string, string> stamps) =>
        config is YamlMappingNode map && Text(Find(map, ContentKey)) is { } content
            ? [.. ComposeVariable().Matches(content).Select(m => m.Value).Where(stamps.ContainsKey)]
            : [];

    /// <summary>The configs a service mounts: <c>- app</c> or <c>- source: app</c>.</summary>
    private static IEnumerable<string> ConfigNames(YamlMappingNode service) =>
        Find(service, ConfigsKey) is YamlSequenceNode list
            ? list.Children.Select(c => Text(c is YamlMappingNode entry ? Find(entry, SourceKey) : c)).OfType<string>()
            : [];

    private static string Checksum(IEnumerable<string> names, IReadOnlyDictionary<string, string> stamps) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(names.Select(n => new[] { n, stamps[n] }))));

    /// <summary>On a copy of the labels: the node may be shared with other services (anchor) or come from a merge.</summary>
    private static void AddLabel(YamlMappingNode service, string checksum)
    {
        YamlNode labels;
        if (Find(service, LabelsKey) is YamlSequenceNode list)
            labels = new YamlSequenceNode([.. list.Children, Quoted($"{Label}={checksum}")]);
        else
        {
            var map = new YamlMappingNode();
            if (Find(service, LabelsKey) is YamlMappingNode own)
                foreach (var (key, value) in own.Children) map.Children[key] = value;
            map.Children[new YamlScalarNode(Label)] = Quoted(checksum);
            labels = map;
        }
        service.Children[new YamlScalarNode(LabelsKey)] = labels;
    }

    private static YamlScalarNode Quoted(string text) => new(text) { Style = ScalarStyle.DoubleQuoted };

    private static string? Text(YamlNode? node) => (node as YamlScalarNode)?.Value;

    /// <summary>The key's value, its own first, then from the mappings merged with <c>&lt;&lt;</c> (the first that has it).</summary>
    private static YamlNode? Find(YamlMappingNode map, string key)
    {
        if (map.Children.TryGetValue(new YamlScalarNode(key), out var value)) return value;
        if (!map.Children.TryGetValue(new YamlScalarNode(MergeKey), out var merged)) return null;
        IEnumerable<YamlNode> sources = merged is YamlSequenceNode list ? list.Children : [merged];
        return sources.OfType<YamlMappingNode>().Select(source => Find(source, key)).FirstOrDefault(found => found is not null);
    }
}
