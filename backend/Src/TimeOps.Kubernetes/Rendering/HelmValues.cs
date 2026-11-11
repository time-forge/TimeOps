using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace TimeOps.Kubernetes.Rendering;

/// <summary>Checks Helm values text before it is stored: empty, or one YAML mapping.</summary>
public static class HelmValues
{
    /// <returns>Null when valid; otherwise a message without the values' content.</returns>
    public static string? Validate(string? yaml)
    {
        if (string.IsNullOrWhiteSpace(yaml)) return null;
        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(yaml));
            if (stream.Documents.Count > 1) return "Values must be a single YAML document.";
            return stream.Documents.Count == 0 || stream.Documents[0].RootNode is YamlMappingNode
                ? null
                : "Values must be a YAML mapping (key: value).";
        }
        catch (YamlException error)
        {
            return $"Values are not valid YAML (line {error.Start.Line}).";
        }
    }
}
