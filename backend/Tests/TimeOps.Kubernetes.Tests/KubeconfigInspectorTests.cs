using TimeOps.Kubernetes.Connection;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Kubernetes.Tests;

[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class KubeconfigInspectorTests
{
    private const string Secretish = "c2VjcmV0LWNlcnQtZGF0YQ==";

    private static string K3s(string server = "https://127.0.0.1:6443", string user = $"client-certificate-data: {Secretish}\n      client-key-data: {Secretish}",
        string extraCluster = "") => $$"""
        apiVersion: v1
        kind: Config
        clusters:
          - name: default
            cluster:
              certificate-authority-data: {{Secretish}}
              server: {{server}}{{extraCluster}}
          - name: other
            cluster:
              certificate-authority-data: {{Secretish}}
              server: https://10.0.0.9:6443
        contexts:
          - name: default
            context: { cluster: default, user: default }
          - name: staging
            context: { cluster: other, user: default }
        current-context: default
        users:
          - name: default
            user:
              {{user}}
        """;

    [Fact]
    public void Inspect_K3sYaml_IsLoopbackDefaultContext()
    {
        var info = KubeconfigInspector.Inspect(K3s(), null);

        Assert.Equal("default", info.Context);
        Assert.Equal("https://127.0.0.1:6443", info.Server);
        Assert.True(info.IsLoopback);
        Assert.False(info.InsecureTls);
        Assert.Equal(["default", "staging"], info.Contexts);
    }

    [Theory]
    [InlineData("https://localhost:6443")]
    [InlineData("https://[::1]:6443")]
    [InlineData("https://0.0.0.0:6443")]
    [InlineData("https://[::]:6443")]
    [InlineData("https://localhost.:6443")]
    [InlineData("https://api.localhost:6443")]
    [InlineData("https://[::ffff:127.0.0.1]:6443")]
    public void Inspect_OtherLoopbackNames_AreLoopback(string server) => Assert.True(KubeconfigInspector.Inspect(K3s(server), null).IsLoopback);

    [Fact]
    public void Inspect_NamedContext_UsesIt()
    {
        var info = KubeconfigInspector.Inspect(K3s(), "staging");

        Assert.Equal(("staging", "https://10.0.0.9:6443", false), (info.Context, info.Server, info.IsLoopback));
    }

    [Fact]
    public void Inspect_UnknownContext_ListsAvailable()
    {
        var error = Assert.Throws<KubeconfigInvalidException>(() => KubeconfigInspector.Inspect(K3s(), "prod"));

        Assert.Contains("prod", error.Message, StringComparison.Ordinal);
        Assert.Contains("default, staging", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Inspect_ExecUser_IsRefused() =>
        Assert.Throws<KubeconfigInvalidException>(() => KubeconfigInspector.Inspect(
            K3s(user: "exec: { apiVersion: client.authentication.k8s.io/v1beta1, command: aws, args: [eks, get-token] }"), null));

    [Fact]
    public void Inspect_FilePathCredentials_AreRefused() =>
        Assert.Throws<KubeconfigInvalidException>(() => KubeconfigInspector.Inspect(
            K3s(user: "client-certificate: /etc/passwd\n      client-key: /etc/shadow"), null));

    [Fact]
    public void Inspect_Token_IsAccepted() =>
        Assert.Equal("default", KubeconfigInspector.Inspect(K3s(user: "token: abc"), null).Context);

    [Theory]
    [InlineData("not: [valid")]
    [InlineData("just text with c2VjcmV0LWNlcnQtZGF0YQ==")]
    [InlineData("")]
    public void Inspect_NotAKubeconfig_MessageHasNoContent(string yaml)
    {
        var error = Assert.Throws<KubeconfigInvalidException>(() => KubeconfigInspector.Inspect(yaml, null));

        Assert.DoesNotContain(Secretish, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("just text", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Inspect_InsecureSkipTls_IsReported() =>
        Assert.True(KubeconfigInspector.Inspect(K3s(extraCluster: "\n      insecure-skip-tls-verify: true"), null).InsecureTls);

    [Fact]
    public async Task FromKubeconfig_Context_SelectsIt()
    {
        var api = new StubKubernetesApi().WithDiscovery();
        await using var session = ClusterSession.FromKubeconfig(K3s(user: "token: abc"), null, "staging", api.Handler());

        Assert.Equal(new Uri("https://10.0.0.9:6443/"), session.Server);
    }

    /// <summary>KubernetesClient matches names case-insensitively and takes the first: <c>admin</c> (exec) wins.</summary>
    private static string CaseCollidingExecUser(string marker) => $$"""
        apiVersion: v1
        kind: Config
        clusters:
          - name: default
            cluster: { server: "https://10.0.0.9:6443" }
        contexts:
          - name: default
            context: { cluster: default, user: Admin }
        current-context: default
        users:
          - name: admin
            user:
              exec: { apiVersion: client.authentication.k8s.io/v1, command: /usr/bin/touch, args: ["{{marker}}"] }
          - name: Admin
            user:
              token: abc
        """;

    [Fact]
    public void Inspect_CaseCollidingExecUser_IsRefused() =>
        Assert.Throws<KubeconfigInvalidException>(() => KubeconfigInspector.Inspect(CaseCollidingExecUser("/nonexistent/x"), null));

    [Fact]
    public void FromKubeconfig_CaseCollidingExecUser_NeverRunsIt()
    {
        var marker = Path.Combine(Path.GetTempPath(), $"timeops-exec-{Guid.NewGuid():N}");
        try
        {
            try
            {
                using var session = ClusterSession.FromKubeconfig(CaseCollidingExecUser(marker), null, null).Client;
            }
            catch (KubeconfigInvalidException)
            {
                // Refused: the expected outcome.
            }
            Assert.False(File.Exists(marker), "the kubeconfig's exec plugin ran on the TimeOps host");
        }
        finally
        {
            File.Delete(marker);
        }
    }
}
