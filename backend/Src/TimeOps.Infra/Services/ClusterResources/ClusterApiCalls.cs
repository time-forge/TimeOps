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
        catch (ClusterConnectException error)
        {
            return error.Failure == ClusterFailure.KubeconfigUnreadable
                ? ClusterErrors.KubeconfigUnreadable(error.Message)
                : ClusterErrors.Unreachable(error.Message);
        }
        catch (KubeApiException error)
        {
            return error.Status switch
            {
                HttpStatusCode.Forbidden => ClusterResourceErrors.Forbidden(error.Message),
                HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => ClusterResourceErrors.Invalid(error.Message),
                _ => Unreachable(cluster, error),
            };
        }
        catch (Exception error) when (error is HttpRequestException or k8s.Autorest.HttpOperationException
                                          or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return Unreachable(cluster, error);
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
