using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using k8s;
using k8s.Autorest;
using k8s.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.ClusterResources;
using TimeOps.Application.Features.Clusters;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Kubernetes;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.Kubernetes.Connection;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.ClusterResourceTest;

/// <summary>Every way a call to a cluster can fail ends in an error of the catalog the page can show, never in a 500.</summary>
public sealed class ClusterCallFailureTests(ClusterCallFailureTests.FailingClusterApiFactory api)
    : IClassFixture<ClusterCallFailureTests.FailingClusterApiFactory>
{
    private const string Reason = "the reason";

    private static readonly Dictionary<string, (Func<Exception> Error, HttpStatusCode Status, string Code)> Cases = new()
    {
        ["kubeconfig unreadable"] = (() => new ClusterConnectException(ClusterFailure.KubeconfigUnreadable, Reason), HttpStatusCode.BadGateway,
            ClusterErrors.Codes.KubeconfigUnreadable),
        ["server unreachable"] = (() => new ClusterConnectException(ClusterFailure.ServerUnreachable, Reason), HttpStatusCode.BadGateway,
            ClusterErrors.Codes.Unreachable),
        ["api 403"] = (() => new KubeApiException(HttpStatusCode.Forbidden, "Forbidden", Reason), HttpStatusCode.Forbidden,
            ClusterResourceErrors.Codes.Forbidden),
        ["api 400"] = (() => new KubeApiException(HttpStatusCode.BadRequest, "BadRequest", Reason), HttpStatusCode.BadRequest,
            ClusterResourceErrors.Codes.Invalid),
        ["api 422"] = (() => new KubeApiException(HttpStatusCode.UnprocessableEntity, "Invalid", Reason), HttpStatusCode.BadRequest,
            ClusterResourceErrors.Codes.Invalid),
        ["api 500"] = (() => new KubeApiException(HttpStatusCode.InternalServerError, "InternalError", Reason), HttpStatusCode.BadGateway,
            ClusterErrors.Codes.Unreachable),
        ["exec 403"] = (() => new KubernetesException(new V1Status { Code = 403, Message = Reason }), HttpStatusCode.Forbidden,
            ClusterResourceErrors.Codes.Forbidden),
        ["exec 500"] = (() => new KubernetesException(new V1Status { Code = 500, Message = Reason }), HttpStatusCode.BadGateway,
            ClusterErrors.Codes.Unreachable),
        ["no connection"] = (() => new HttpRequestException(Reason), HttpStatusCode.BadGateway, ClusterErrors.Codes.Unreachable),
        ["client error"] = (() => new HttpOperationException(Reason), HttpStatusCode.BadGateway, ClusterErrors.Codes.Unreachable),
        ["web socket"] = (() => new WebSocketException(Reason), HttpStatusCode.BadGateway, ClusterErrors.Codes.Unreachable),
        ["timeout"] = (() => new TaskCanceledException(Reason), HttpStatusCode.BadGateway, ClusterErrors.Codes.Unreachable),
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> CaseNames() => [.. Cases.Keys];

    private async Task<HttpResponseMessage> ListPodsAsync(Func<Exception> error)
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.ImportAsync(ws);
        api.Errors[cluster.Id] = error;
        return await ws.Client.GetAsync(ws.Url($"{ClusterEndpoints.Group}/{cluster.Id}/resources/pods"), Ct);
    }

    [Theory]
    [MemberData(nameof(CaseNames))]
    public async Task List_ClusterFails_ReturnsTheCatalogError(string name)
    {
        var (error, status, code) = Cases[name];

        var body = await ApiAssert.Error(await ListPodsAsync(error), status, code);

        Assert.Contains(Reason, body.Message, StringComparison.Ordinal);
    }

    /// <summary>A bug is not a cluster problem: it stays a 500 and its message stays in the log.</summary>
    [Fact]
    public async Task List_UnexpectedException_IsNotHiddenAsAClusterError()
    {
        var response = await ListPodsAsync(() => new InvalidOperationException(Reason));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain(Reason, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    /// <summary>The real connector, except for clusters of <see cref="Errors"/>: opening a session to them throws.</summary>
    public sealed class FailingClusterApiFactory : ClusterApiFactory
    {
        public ConcurrentDictionary<Guid, Func<Exception>> Errors { get; } = new();

        protected override void ConfigureTestServices(IServiceCollection services)
        {
            base.ConfigureTestServices(services);
            services.AddScoped<ClusterConnector>();
            services.Replace(ServiceDescriptor.Scoped<IClusterConnector>(sp => new FailingConnector(sp.GetRequiredService<ClusterConnector>(), Errors)));
        }
    }

    private sealed class FailingConnector(ClusterConnector inner, ConcurrentDictionary<Guid, Func<Exception>> errors) : IClusterConnector
    {
        public Task<IClusterSession> OpenAsync(Cluster cluster, CancellationToken ct) =>
            errors.TryGetValue(cluster.Id, out var error) ? throw error() : inner.OpenAsync(cluster, ct);

        public Task StoreServerKubeconfigAsync(Cluster cluster, string actor, CancellationToken ct) =>
            inner.StoreServerKubeconfigAsync(cluster, actor, ct);
    }
}
