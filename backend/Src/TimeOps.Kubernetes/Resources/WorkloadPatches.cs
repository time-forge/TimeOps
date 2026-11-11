using System.Globalization;
using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Manifests;

namespace TimeOps.Kubernetes.Resources;

/// <summary>Patch bodies for the workload actions (what <c>kubectl rollout restart</c> / <c>kubectl scale</c> send).</summary>
public static class WorkloadPatches
{
    public const string RestartedAtAnnotation = "kubectl.kubernetes.io/restartedAt";
    public const int MaxReplicas = 1000;
    public const string ScaleSubresource = "/scale";
    private const string SpecField = "spec";
    private const string TemplateField = "template";
    private const string ReplicasField = "replicas";

    /// <summary>Strategic-merge patch: a new pod-template annotation rolls every pod.</summary>
    public static JsonObject Restart(DateTime now) => new()
    {
        [SpecField] = new JsonObject
        {
            [TemplateField] = new JsonObject
            {
                [Manifest.MetadataField] = new JsonObject
                {
                    [Manifest.AnnotationsField] = new JsonObject
                    {
                        [RestartedAtAnnotation] = now.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                    },
                },
            },
        },
    };

    /// <summary>Merge patch of the <c>/scale</c> subresource.</summary>
    public static JsonObject Scale(int replicas)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(replicas);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(replicas, MaxReplicas);
        return new JsonObject { [SpecField] = new JsonObject { [ReplicasField] = replicas } };
    }
}
