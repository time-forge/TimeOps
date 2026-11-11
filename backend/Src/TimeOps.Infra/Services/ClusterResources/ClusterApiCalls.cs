using System.Net;
using FluentResults;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.ClusterResources;
using TimeOps.Application.Features.Clusters;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Kubernetes;
using TimeOps.Kubernetes.Connection;

namespace TimeOps.Infra.Services.ClusterResources;

/// <summary>
/// One call against a cluster's API for the resource pages: loads the cluster, opens a direct session, runs the work
/// and maps every API or connection failure to an error of the catalogs. The cluster's recorded status is not changed
/// (pages poll; the overview's Test records status).
/// </summary>
internal static class ClusterApiCalls
{
    private const string ApiUnreachablePrefix = "The Kubernetes API did not answer: ";

    public static async Task<Result<T>> RunAsync<T>(IClusterRepository clusters, IClusterConnector connector, Guid workspaceId, Guid clusterId,
        Func<IClusterSession, Cluster, Task<Result<T>>> work, CancellationToken ct)
    {
        var cluster = await clusters.FindAsync(workspaceId, clusterId, ct);
        if (cluster is null) return ClusterErrors.NotFound(clusterId);
        try
        {
            await using var session = await connector.OpenAsync(cluster, ct);
            return await work(session, cluster);
        }
        catch (Exception error) when (Map(cluster, error, ct) is { } mapped)
        {
            return mapped;
        }
    }

    /// <summary>
    /// Like <see cref="RunAsync{T}"/>, but on success the session stays open and belongs to the result (a pod shell
    /// reads from it until it closes); on failure it is disposed here.
    /// </summary>
    public static async Task<Result<T>> RunKeepingSessionAsync<T>(IClusterRepository clusters, IClusterConnector connector,
        Guid workspaceId, Guid clusterId, Func<IClusterSession, Cluster, Task<Result<T>>> work, CancellationToken ct)
    {
        var cluster = await clusters.FindAsync(workspaceId, clusterId, ct);
        if (cluster is null) return ClusterErrors.NotFound(clusterId);
        IClusterSession? session = null;
        try
        {
            session = await connector.OpenAsync(cluster, ct);
            var result = await work(session, cluster);
            if (result.IsSuccess) session = null; // owned by the result now
            return result;
        }
        catch (Exception error) when (Map(cluster, error, ct) is { } mapped)
        {
            return mapped;
        }
        finally
        {
            if (session is not null) await session.DisposeAsync();
        }
    }

    /// <summary>The catalog error for an API or connection failure; null for anything else (rethrown).</summary>
    private static AppError? Map(Cluster cluster, Exception error, CancellationToken ct)
    {
        switch (error)
        {
            case ClusterConnectException connect:
                return connect.Failure == ClusterFailure.KubeconfigUnreadable
                    ? ClusterErrors.KubeconfigUnreadable(connect.Message)
                    : ClusterErrors.Unreachable(connect.Message);
            case KubeApiException api:
                return api.Status switch
                {
                    HttpStatusCode.Forbidden => ClusterResourceErrors.Forbidden(api.Message),
                    HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => ClusterResourceErrors.Invalid(api.Message),
                    _ => Unreachable(cluster, api),
                };
            case k8s.KubernetesException { Status.Code: (int)HttpStatusCode.Forbidden } forbidden: // exec WebSocket refused
                return ClusterResourceErrors.Forbidden(forbidden.Status.Message ?? forbidden.Message);
            case HttpRequestException or k8s.Autorest.HttpOperationException or System.Net.WebSockets.WebSocketException
                or k8s.KubernetesException:
            case TaskCanceledException when !ct.IsCancellationRequested:
                return Unreachable(cluster, error);
            default:
                return null;
        }
    }

    /// <summary>A result without a value (delete, restart, scale).</summary>
    public static async Task<Result> RunAsync(IClusterRepository clusters, IClusterConnector connector, Guid workspaceId, Guid clusterId,
        Func<IClusterSession, Cluster, Task<Result>> work, CancellationToken ct)
    {
        var result = await RunAsync<bool>(clusters, connector, workspaceId, clusterId,
            async (session, cluster) => (await work(session, cluster)).ToResult(true), ct);
        return result.ToResult();
    }

    private static AppError Unreachable(Cluster cluster, Exception error) =>
        ClusterErrors.Unreachable(ApiUnreachablePrefix + KubeConnectionErrors.Describe(error)
            + (cluster.Source == ClusterSource.Server ? KubeConnectionErrors.ServerClusterHint : ""));
}
