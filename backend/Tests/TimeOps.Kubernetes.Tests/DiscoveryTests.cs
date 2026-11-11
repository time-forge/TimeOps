using TimeOps.Kubernetes.Discovery;
using TimeOps.Kubernetes.Manifests;
using Xunit;

namespace TimeOps.Kubernetes.Tests;

public sealed class DiscoveryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Manifest M(string yaml) => ManifestParser.Parse(yaml).Single();

    [Fact]
    public async Task Resolve_CoreKind_UsesApiV1()
    {
        var api = new StubKubernetesApi().WithDiscovery();
        await using var session = api.Session();

        var resource = await session.Discovery.ResolveAsync("v1", "ConfigMap", Ct);

        Assert.Equal(new ResourceRef("", "v1", "configmaps", true), resource);
        var request = Assert.Single(api.Requests);
        Assert.Equal("/api/v1", request.PathAndQuery);
        Assert.Equal("Bearer test-token", request.Authorization);
    }

    [Fact]
    public async Task Resolve_GroupKind_UsesApis()
    {
        await using var session = new StubKubernetesApi().WithDiscovery().Session();

        Assert.Equal(new ResourceRef("apps", "v1", "deployments", true), await session.Discovery.ResolveAsync("apps/v1", "Deployment", Ct));
        Assert.Equal(new ResourceRef("", "v1", "namespaces", false), await session.Discovery.ResolveAsync("v1", "Namespace", Ct));
    }

    [Fact]
    public async Task Resolve_IsCachedPerGroupVersion_AndSkipsSubresources()
    {
        var api = new StubKubernetesApi().WithDiscovery();
        await using var session = api.Session();

        await session.Discovery.ResolveAsync("v1", "ConfigMap", Ct);
        var pod = await session.Discovery.ResolveAsync("v1", "Pod", Ct);

        Assert.Single(api.Requests, r => r.PathAndQuery == "/api/v1");
        Assert.Equal("pods", pod.Plural);
    }

    [Fact]
    public async Task Resolve_UnknownKind_Throws()
    {
        await using var session = new StubKubernetesApi().WithDiscovery().Session();

        var error = await Assert.ThrowsAsync<UnknownKindException>(() => session.Discovery.ResolveAsync("example.com/v1", "Gadget", Ct));

        Assert.Contains("example.com/v1 Gadget", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Resolve_UnknownGroup_Throws()
    {
        await using var session = new StubKubernetesApi().WithDiscovery().Session();

        await Assert.ThrowsAsync<UnknownKindException>(() => session.Discovery.ResolveAsync("nope.io/v1", "Thing", Ct));
    }

    [Fact]
    public void Normalize_NamespacedWithoutNamespace_UsesAppNamespace()
    {
        var normalized = ResourceDiscovery.Normalize(M("apiVersion: v1\nkind: ConfigMap\nmetadata: { name: a }"),
            new ResourceRef("", "v1", "configmaps", true), "apps");

        Assert.Equal("apps", normalized.Namespace);
        Assert.Equal("apps", (string?)normalized.Body["metadata"]!["namespace"]);
    }

    [Fact]
    public void Normalize_ClusterScoped_DropsNamespace()
    {
        var normalized = ResourceDiscovery.Normalize(M("apiVersion: v1\nkind: Namespace\nmetadata: { name: apps, namespace: x }"),
            new ResourceRef("", "v1", "namespaces", false), "apps");

        Assert.Null(normalized.Namespace);
        Assert.Null(normalized.Body["metadata"]!["namespace"]);
    }

    [Fact]
    public async Task Session_SendsBearerToken_AndReadsServerVersion()
    {
        var api = new StubKubernetesApi().WithDiscovery();
        await using var session = api.Session();

        Assert.Equal("v1.37.1+k3s1", await session.ServerVersionAsync(Ct));
        Assert.Equal("Bearer test-token", Assert.Single(api.Requests).Authorization);
    }

    [Fact]
    public async Task FromKubeconfig_ServerOverride_ReplacesServerUrl()
    {
        var api = new StubKubernetesApi().WithDiscovery();
        var yaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "kubeconfig.yaml"));
        await using var session = TimeOps.Kubernetes.Connection.ClusterSession.FromKubeconfig(yaml, new Uri("https://127.0.0.1:40123"), null, api);

        await session.ServerVersionAsync(Ct);

        Assert.Equal(new Uri("https://127.0.0.1:40123/"), session.Server);
    }

    [Fact]
    public async Task Resolve_FailedDiscovery_IsNotCached()
    {
        var calls = 0;
        var api = new StubKubernetesApi().WithDiscovery();
        api.On("GET", "/apis/apps/v1", _ => ++calls == 1
            ? (System.Net.HttpStatusCode.Forbidden, """{"kind":"Status","reason":"Forbidden","message":"forbidden"}""")
            : (System.Net.HttpStatusCode.OK, """{"resources":[{"name":"deployments","kind":"Deployment","namespaced":true}]}"""));
        await using var session = api.Session();

        await Assert.ThrowsAsync<TimeOps.Kubernetes.Connection.KubeApiException>(() => session.Discovery.ResolveAsync("apps/v1", "Deployment", Ct));
        var resource = await session.Discovery.ResolveAsync("apps/v1", "Deployment", Ct);

        Assert.Equal("deployments", resource.Plural);
    }
}
