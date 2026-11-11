using TimeOps.Kubernetes.Manifests;

namespace TimeOps.Kubernetes.Rendering;

/// <summary>Plain YAML: parsed as it is (no helm).</summary>
public static class RawYamlRenderer
{
    public static RenderResult Render(string yaml)
    {
        try
        {
            return new RenderResult(ManifestParser.Parse(yaml));
        }
        catch (ManifestFormatException error)
        {
            throw new RenderException(error.Message, error);
        }
    }
}
