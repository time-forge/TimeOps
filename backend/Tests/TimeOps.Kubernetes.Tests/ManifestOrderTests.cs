using TimeOps.Kubernetes.Manifests;
using Xunit;

namespace TimeOps.Kubernetes.Tests;

public sealed class ManifestOrderTests
{
    private static Manifest M(string apiVersion, string kind, string name = "x") =>
        ManifestParser.Parse($"apiVersion: {apiVersion}\nkind: {kind}\nmetadata: {{ name: {name} }}").Single();

    [Fact]
    public void Sort_FollowsSpecOrder()
    {
        var shuffled = new[]
        {
            M("networking.k8s.io/v1", "Ingress"), M("apps/v1", "Deployment"), M("v1", "Service"), M("v1", "ConfigMap"),
            M("v1", "Namespace"), M("apiextensions.k8s.io/v1", "CustomResourceDefinition"), M("v1", "ServiceAccount"),
            M("v1", "PersistentVolumeClaim"), M("example.com/v1", "Widget"), M("rbac.authorization.k8s.io/v1", "Role"),
            M("v1", "Secret"), M("batch/v1", "Job"),
        };

        var sorted = ManifestOrder.Sort(shuffled).Select(m => m.Kind);

        Assert.Equal(["Namespace", "CustomResourceDefinition", "ServiceAccount", "Role", "ConfigMap", "Secret",
            "PersistentVolumeClaim", "Service", "Deployment", "Job", "Ingress", "Widget"], sorted);
    }

    [Fact]
    public void Sort_IsStableWithinARank() =>
        Assert.Equal(["b", "a"], ManifestOrder.Sort([M("v1", "ConfigMap", "b"), M("v1", "ConfigMap", "a")]).Select(m => m.Name));
}
