using System.Net;
using k8s;
using k8s.KubeConfigModels;
using TimeOps.Kubernetes.Manifests;

namespace TimeOps.Kubernetes.Connection;

/// <summary>What TimeOps needs to know about a pasted kubeconfig (no secrets).</summary>
/// <param name="Context">The context used (the requested one, or <c>current-context</c>).</param>
/// <param name="Server">Its cluster's API server URL as written in the file.</param>
/// <param name="IsLoopback">The server is 127.0.0.1 / ::1 / localhost: unusable from another machine without an override.</param>
/// <param name="InsecureTls">The cluster entry sets <c>insecure-skip-tls-verify</c>.</param>
public sealed record KubeconfigInfo(string Context, string Server, bool IsLoopback, bool InsecureTls, IReadOnlyList<string> Contexts);

/// <summary>The kubeconfig cannot be used. The message never quotes the file.</summary>
public sealed class KubeconfigInvalidException(string message) : Exception(message);

/// <summary>
/// Checks a pasted kubeconfig before it is stored: it parses, the context exists with a cluster and a user, the server
/// is an http(s) URL, and the user authenticates with embedded data (client certificate / key data or a token).
/// Plugins (<c>exec</c>, <c>auth-provider</c>) and file paths are refused: they would run programs or read files on
/// the TimeOps host.
/// </summary>
public static class KubeconfigInspector
{
    private const string NotAKubeconfig = "This is not a kubeconfig (YAML with clusters, contexts and users).";
    private const string NoContext = "The kubeconfig has no current-context; choose a context.";
    private const string PluginAuth = "The kubeconfig user authenticates with a plugin (exec / auth-provider), which TimeOps does not run. Use a kubeconfig with a client certificate or a token.";
    private const string FileAuth = "The kubeconfig refers to files on disk (certificate-authority / client-certificate / client-key). Paste a kubeconfig with the data embedded (…-data fields).";
    private const string NoCredentials = "The kubeconfig user has no client certificate (client-certificate-data and client-key-data) or token.";
    private const string BadServer = "The cluster's server is not an http(s) URL.";
    private const string LocalhostName = "localhost";
    private const string LocalhostSuffix = ".localhost";

    public static KubeconfigInfo Inspect(string yaml, string? context) => Prepare(yaml, context).Info;

    /// <summary>
    /// Inspects the kubeconfig and returns a copy that holds only the inspected context, cluster and user. Sessions are
    /// built from that copy, so KubernetesClient can never pick another entry than the one checked here.
    /// </summary>
    internal static (KubeconfigInfo Info, K8SConfiguration Config) Prepare(string yaml, string? context)
    {
        K8SConfiguration? config;
        try
        {
            if (string.IsNullOrWhiteSpace(yaml)) config = null;
            else
            {
                // Typed reading recurses too: the limits first (SEC-57), a refusal is not a kubeconfig.
                YamlLimits.Load(yaml);
                config = KubernetesYaml.Deserialize<K8SConfiguration>(yaml);
            }
        }
        catch (Exception)
        {
            // Parser messages can quote the input: never pass them on.
            throw new KubeconfigInvalidException(NotAKubeconfig);
        }
        var contexts = config?.Contexts?.Where(c => !string.IsNullOrEmpty(c.Name)).ToList() ?? [];
        if (config is null || contexts.Count == 0 || config.Clusters is null || config.Users is null)
            throw new KubeconfigInvalidException(NotAKubeconfig);

        var names = contexts.Select(c => c.Name).ToList();
        var wanted = string.IsNullOrWhiteSpace(context) ? config.CurrentContext : context.Trim();
        if (string.IsNullOrWhiteSpace(wanted)) throw new KubeconfigInvalidException(NoContext);
        // Same lookup as KubernetesClient (first match, case-insensitive), so the checked entry is the one it would use.
        var selected = contexts.FirstOrDefault(c => SameName(c.Name, wanted))
            ?? throw new KubeconfigInvalidException($"The kubeconfig has no context '{wanted}'. Contexts: {string.Join(", ", names)}.");

        var clusterEntry = config.Clusters.FirstOrDefault(c => SameName(c.Name, selected.ContextDetails?.Cluster));
        var cluster = clusterEntry?.ClusterEndpoint
            ?? throw new KubeconfigInvalidException($"Context '{selected.Name}' refers to a cluster that is not in the kubeconfig.");
        var userEntry = config.Users.FirstOrDefault(u => SameName(u.Name, selected.ContextDetails?.User));
        var user = userEntry?.UserCredentials
            ?? throw new KubeconfigInvalidException($"Context '{selected.Name}' refers to a user that is not in the kubeconfig.");

        if (user.ExternalExecution is not null || user.AuthProvider is not null) throw new KubeconfigInvalidException(PluginAuth);
        if (!string.IsNullOrEmpty(cluster.CertificateAuthority) || !string.IsNullOrEmpty(user.ClientCertificate) || !string.IsNullOrEmpty(user.ClientKey))
            throw new KubeconfigInvalidException(FileAuth);
        var hasCertificate = !string.IsNullOrEmpty(user.ClientCertificateData) && !string.IsNullOrEmpty(user.ClientKeyData);
        if (!hasCertificate && string.IsNullOrEmpty(user.Token)) throw new KubeconfigInvalidException(NoCredentials);

        if (!Uri.TryCreate(cluster.Server, UriKind.Absolute, out var server) || (server.Scheme != Uri.UriSchemeHttps && server.Scheme != Uri.UriSchemeHttp))
            throw new KubeconfigInvalidException(BadServer);

        var info = new KubeconfigInfo(selected.Name, cluster.Server!, IsLoopback(server), cluster.SkipTlsVerify, names);
        var minimal = new K8SConfiguration
        {
            ApiVersion = config.ApiVersion,
            Kind = config.Kind,
            CurrentContext = selected.Name,
            Contexts = [selected],
            Clusters = [clusterEntry!],
            Users = [userEntry!],
        };
        return (info, minimal);
    }

    private static bool SameName(string? name, string? wanted) =>
        name is not null && wanted is not null && name.Equals(wanted, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 127.0.0.0/8, ::1, localhost (and <c>*.localhost</c>), or the unspecified address 0.0.0.0 / :: (KubernetesClient
    /// connects to the loopback for it), IPv4-mapped forms included.
    /// </summary>
    public static bool IsLoopback(Uri server)
    {
        var host = server.Host.Trim('[', ']').TrimEnd('.');
        if (string.Equals(host, LocalhostName, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(LocalhostSuffix, StringComparison.OrdinalIgnoreCase))
            return true;
        if (!IPAddress.TryParse(host, out var address)) return false;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any);
    }
}
