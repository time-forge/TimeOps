using k8s;
using TimeOps.Kubernetes.Discovery;

namespace TimeOps.Kubernetes.Connection;

public sealed class ClusterSession : IClusterSession
{
    private readonly k8s.Kubernetes _client;

    private ClusterSession(k8s.Kubernetes client)
    {
        _client = client;
        Rest = new KubeRest(client);
        Discovery = new ResourceDiscovery(Rest);
    }

    public IKubernetes Client => _client;

    public ResourceDiscovery Discovery { get; }

    public KubeRest Rest { get; }

    /// <summary>The API server URL this session talks to.</summary>
    public Uri Server => _client.BaseUri;

    /// <summary>
    /// Builds a session from kubeconfig text (kept in memory only). <paramref name="serverOverride"/> replaces the
    /// cluster's server URL, e.g. with the local end of an SSH tunnel; TLS still verifies against the kubeconfig's CA.
    /// </summary>
    /// <param name="context">Context to use; null = the file's <c>current-context</c>.</param>
    public static ClusterSession FromKubeconfig(string kubeconfigYaml, Uri? serverOverride, string? context, params DelegatingHandler[] handlers)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kubeconfigYaml);
        // Only the inspected context / cluster / user reach KubernetesClient: no plugin, no file path, no other entry.
        var (_, minimal) = KubeconfigInspector.Prepare(kubeconfigYaml, context);
        var config = KubernetesClientConfiguration.BuildConfigFromConfigObject(minimal);
        if (serverOverride is not null)
            config.Host = serverOverride.ToString();
        return new ClusterSession(new k8s.Kubernetes(config, handlers));
    }

    public async Task<string> ServerVersionAsync(CancellationToken ct) =>
        (await _client.Version.GetCodeAsync(ct).ConfigureAwait(false)).GitVersion;

    public ValueTask DisposeAsync()
    {
        _client.Dispose();
        return ValueTask.CompletedTask;
    }
}
