using TimeOps.Kubernetes.Manifests;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace TimeOps.Application.Features.Docker;

/// <summary>
/// The services of a compose file in start order: a service after the ones it <c>depends_on</c> (a list or a mapping),
/// ties by name. A cycle or an unreadable file leaves the rest in name order (compose refuses those files anyway).
/// </summary>
public static class ComposeOrder
{
    private const string ServicesKey = "services";
    private const string DependsOnKey = "depends_on";

    public static IReadOnlyList<string> StartOrder(string? compose)
    {
        var dependencies = Dependencies(compose);
        var order = new List<string>();
        var remaining = new SortedDictionary<string, HashSet<string>>(dependencies, StringComparer.Ordinal);
        while (remaining.Count > 0)
        {
            var ready = remaining.Where(r => r.Value.All(d => !remaining.ContainsKey(d))).Select(r => r.Key).ToList();
            if (ready.Count == 0) ready = [.. remaining.Keys]; // a cycle: name order for the rest
            foreach (var service in ready)
            {
                order.Add(service);
                remaining.Remove(service);
            }
        }
        return order;
    }

    private static Dictionary<string, HashSet<string>> Dependencies(string? compose)
    {
        var result = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(compose)) return result;
        YamlStream stream;
        try
        {
            stream = YamlLimits.Load(compose);
        }
        catch (YamlException)
        {
            return result;
        }
        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root
            || !root.Children.TryGetValue(new YamlScalarNode(ServicesKey), out var servicesNode) || servicesNode is not YamlMappingNode services)
            return result;
        foreach (var (key, value) in services.Children)
        {
            if (key is not YamlScalarNode { Value: { Length: > 0 } name }) continue;
            var depends = new HashSet<string>(StringComparer.Ordinal);
            if (value is YamlMappingNode service && service.Children.TryGetValue(new YamlScalarNode(DependsOnKey), out var dependsOn))
            {
                IEnumerable<YamlNode> names = dependsOn switch
                {
                    YamlSequenceNode list => list.Children,
                    YamlMappingNode map => map.Children.Keys,
                    _ => [],
                };
                foreach (var dependency in names.OfType<YamlScalarNode>())
                    if (dependency.Value is { Length: > 0 } dependencyName) depends.Add(dependencyName);
            }
            result[name] = depends;
        }
        return result;
    }
}
