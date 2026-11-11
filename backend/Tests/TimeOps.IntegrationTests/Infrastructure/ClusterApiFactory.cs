using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TimeOps.Infra.Kubernetes;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using TimeOps.Kubernetes.Connection;
using TimeOps.Kubernetes.Rendering;
using TimeOps.Kubernetes.Tests;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.IntegrationTests.Infrastructure;

/// <summary>
/// Fake SSH plus a stub Kubernetes API: the real SSH-tunnel connector runs (kubeconfig read, forward), and every API
/// session it opens talks to <see cref="Kube"/>.
/// </summary>
public sealed class ClusterApiFactory : TimeOpsApiFactory
{
    public FakeSshConnector Ssh { get; } = new();

    public StubKubernetesApi Kube { get; } = new StubKubernetesApi().WithDiscovery();

    public FakeManifestRenderer Renderer { get; } = new();

    /// <summary>Pod shells (exec) without a WebSocket.</summary>
    public FakePodShellOpener PodShells { get; } = new();

    /// <summary>Everything logged by the Api (assert that no secret value reaches it).</summary>
    public CapturingLoggerProvider Logs { get; } = new();

    /// <summary>Applications whose run start throws (<see cref="FaultyAppRunService"/>).</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<Guid, bool> ThrowOnStart { get; } = new();

    /// <summary>Host prefixes of an API address that fail: no answer, or a certificate that does not match.</summary>
    public const string UnreachableApiPrefix = "unreachable";
    public const string BadTlsApiPrefix = "badtls";

    /// <summary>Host prefix of an API whose token may not list nodes (403 on <c>/api/v1/nodes</c>).</summary>
    public const string ForbiddenNodesApiPrefix = "nonodes";

    /// <summary>Host prefix of an API that answers /version anonymously but rejects the credentials (401 on nodes).</summary>
    public const string RejectedCredentialsApiPrefix = "badcreds";

    /// <summary>Host prefix of an API whose client fails with an unexpected exception type.</summary>
    public const string CrashingApiPrefix = "crash";

    /// <summary>Every session opened: (API URL used, context).</summary>
    public System.Collections.Concurrent.ConcurrentQueue<(Uri? Server, string? Context)> Sessions { get; } = new();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Singleton<ISshConnector>(Ssh));
        services.Replace(ServiceDescriptor.Singleton<IClusterSessionFactory>(new StubSessionFactory(Kube, Sessions)));
        services.Replace(ServiceDescriptor.Singleton<IManifestRenderer>(Renderer));
        services.Replace(ServiceDescriptor.Singleton<TimeOps.Kubernetes.Exec.IPodShellOpener>(PodShells));
        services.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(Logs);
        services.AddScoped<TimeOps.Infra.Services.Apps.AppRunService>();
        services.Replace(ServiceDescriptor.Scoped<TimeOps.Application.Features.Apps.IAppRunService>(sp =>
            new FaultyAppRunService(sp.GetRequiredService<TimeOps.Infra.Services.Apps.AppRunService>(), ThrowOnStart)));
    }

    /// <summary>
    /// Sessions over <see cref="Kube"/>, whatever the URL; an API host named <c>unreachable.*</c> / <c>badtls.*</c> fails
    /// like a closed port / a certificate that does not cover the address.
    /// </summary>
    private sealed class StubSessionFactory(StubKubernetesApi kube, System.Collections.Concurrent.ConcurrentQueue<(Uri?, string?)> sessions)
        : IClusterSessionFactory
    {
        public IClusterSession Create(string kubeconfigYaml, Uri? server, string? context)
        {
            sessions.Enqueue((server, context));
            var host = server?.Host ?? "";
            DelegatingHandler handler = host.StartsWith(UnreachableApiPrefix, StringComparison.Ordinal)
                ? new FailingHandler(new HttpRequestException("Connection refused (" + host + ":6443)"))
                : host.StartsWith(BadTlsApiPrefix, StringComparison.Ordinal)
                    ? new FailingHandler(new HttpRequestException("The SSL connection could not be established.",
                        new System.Security.Authentication.AuthenticationException("The remote certificate is invalid: RemoteCertificateNameMismatch")))
                    : host.StartsWith(ForbiddenNodesApiPrefix, StringComparison.Ordinal)
                        ? new NodesStatusHandler(kube, System.Net.HttpStatusCode.Forbidden)
                        : host.StartsWith(RejectedCredentialsApiPrefix, StringComparison.Ordinal)
                        ? new NodesStatusHandler(kube, System.Net.HttpStatusCode.Unauthorized)
                        : host.StartsWith(CrashingApiPrefix, StringComparison.Ordinal)
                            ? new FailingHandler(new InvalidOperationException("token provider failed"))
                            : kube.Handler();
            return ClusterSession.FromKubeconfig(kubeconfigYaml, server, context, handler);
        }
    }

    /// <summary>Answers <c>/api/v1/nodes</c> with <paramref name="status"/>; everything else goes to the stub.</summary>
    private sealed class NodesStatusHandler(StubKubernetesApi kube, System.Net.HttpStatusCode status) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            request.RequestUri!.AbsolutePath == "/api/v1/nodes"
                ? Task.FromResult(new HttpResponseMessage(status)
                {
                    Content = new StringContent($$"""{"kind":"Status","status":"Failure","reason":"{{status}}","code":{{(int)status}}}""",
                        System.Text.Encoding.UTF8, "application/json"),
                })
                : kube.HandleAsync(request, ct);
    }

    private sealed class FailingHandler(Exception error) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromException<HttpResponseMessage>(error);
    }
}
