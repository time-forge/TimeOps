using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.ClusterResources;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Application.Services;
using TimeOps.Contracts.ClusterResources;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Kubernetes.Connection;
using TimeOps.Kubernetes.Resources;

namespace TimeOps.Infra.Services.ClusterResources;

public sealed class WorkloadService(
    IClusterRepository clusters,
    IClusterConnector connector,
    TimeProvider time,
    IAuditService audit,
    IAppRepository apps,
    IWorkspaceAccessService access,
    IValidator<ScaleWorkloadRequest> scaleValidator) : IWorkloadService
{
    private const string Restarted = "restarted";
    private const string Scaled = "scaled";

    public async Task<Result> RestartAsync(Guid workspaceId, Guid clusterId, string kind, string ns, string name, CancellationToken ct)
    {
        var target = Workload(kind, ns, ResourceActions.Restart, Restarted);
        if (target.IsFailed) return target.ToResult();
        var (resource, scope) = target.Value;
        var patch = WorkloadPatches.Restart(time.GetUtcNow().UtcDateTime);
        var result = await PatchAsync(workspaceId, clusterId, resource, scope, name, string.Empty, patch, KubeRest.StrategicMergePatchContentType, ct);
        if (result.IsSuccess)
            await audit.RecordAsync(ResourceAudit.Entry(workspaceId, clusterId, resource, scope, name, AuditActions.WorkloadRestart), ct);
        return result;
    }

    public async Task<Result> ScaleAsync(Guid workspaceId, Guid clusterId, string kind, string ns, string name, ScaleWorkloadRequest request,
        CancellationToken ct)
    {
        var validation = await scaleValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var target = Workload(kind, ns, ResourceActions.Scale, Scaled);
        if (target.IsFailed) return target.ToResult();
        var (resource, scope) = target.Value;
        var result = await PatchAsync(workspaceId, clusterId, resource, scope, name, WorkloadPatches.ScaleSubresource,
            WorkloadPatches.Scale(request.Replicas), KubeRest.MergePatchContentType, ct);
        if (result.IsSuccess)
            await audit.RecordAsync(ResourceAudit.Entry(workspaceId, clusterId, resource, scope, name, AuditActions.WorkloadScale,
                new Dictionary<string, object?> { [ResourceAudit.ReplicasDetail] = request.Replicas }), ct);
        return result;
    }

    private static Result<(ResourceKind Kind, string Namespace)> Workload(string kind, string ns, ResourceActions action, string verb)
    {
        var target = ClusterResourceService.Target(kind, ns);
        if (target.IsFailed) return target.ToResult();
        var (resource, scope) = target.Value;
        if (!resource.Allows(action) || scope is null) return ClusterResourceErrors.ActionUnsupported(resource.Kind, verb);
        return (resource, scope);
    }

    private Task<Result> PatchAsync(Guid workspaceId, Guid clusterId, ResourceKind kind, string ns, string name, string subresource,
        System.Text.Json.Nodes.JsonObject patch, string contentType, CancellationToken ct) =>
        ClusterApiCalls.RunAsync(clusters, connector, workspaceId, clusterId, async (session, _) =>
        {
            var path = ResourceKinds.ObjectPath(kind, ns, name);
            // A PATCH of a missing object answers 404; check first so the error names the object.
            if (await session.Rest.GetAsync(path, ct) is not { } live) return ClusterResourceErrors.NotFound(kind.Kind, ns, name);
            // An application's workload follows its environment; anything else on the cluster is the cluster editors'.
            var app = ResourceSummaries.AppId(live) is { } appId ? await apps.FindAsync(workspaceId, appId, ct) : null;
            var allowed = app?.ClusterId == clusterId
                ? await access.RequireEnvironmentAsync(workspaceId, app.EnvironmentId, ct)
                : await access.RequireAsync(workspaceId, Permissions.Clusters.Edit, ct);
            if (allowed.IsFailed) return allowed;
            await session.Rest.PatchAsync(path + subresource, patch, contentType, ct);
            return Result.Ok();
        }, ct);
}
