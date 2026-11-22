using System.Net;
using System.Text.Json.Nodes;
using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.ClusterResources;
using TimeOps.Application.Services;
using TimeOps.Contracts.ClusterResources;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Kubernetes.Connection;
using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Resources;

namespace TimeOps.Infra.Services.ClusterResources;

/// <summary>
/// A cluster ConfigMap's values changed per key from the detail sheet: a merge patch conditional on the version the
/// sheet loaded, audited as <c>resource.update</c> naming keys only (like an Edit YAML).
/// </summary>
public sealed class ClusterConfigMapService(
    IClusterRepository clusters,
    IClusterConnector connector,
    IAuditService audit,
    IValidator<UpdateConfigMapDataRequest> updateValidator) : IClusterConfigMapService
{
    public async Task<Result<ConfigMapDataResponse>> UpdateAsync(Guid workspaceId, Guid clusterId, string ns, string name,
        UpdateConfigMapDataRequest request, CancellationToken ct)
    {
        var validation = await updateValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (string.IsNullOrWhiteSpace(ns)) return ClusterResourceErrors.NamespaceRequired(ResourceKinds.ConfigMap.Kind);
        var scope = ns.Trim();
        var set = request.Set ?? new Dictionary<string, string>();
        var remove = request.Remove ?? [];

        return await ClusterApiCalls.RunAsync<ConfigMapDataResponse>(clusters, connector, workspaceId, clusterId, async (session, _) =>
        {
            var path = ResourceKinds.ObjectPath(ResourceKinds.ConfigMap, scope, name);
            // The live object names the object in a 404 and tells which map (data / binaryData) a removed key is in.
            var live = await session.Rest.GetAsync(path, ct);
            if (live is null) return ClusterResourceErrors.NotFound(ResourceKinds.ConfigMap.Kind, scope, name);
            JsonObject updated;
            try
            {
                updated = await session.Rest.PatchAsync(path, ConfigMapData.Patch(live, request.ResourceVersion, set, remove),
                    KubeRest.MergePatchContentType, ct);
            }
            catch (KubeApiException error) when (error.Status == HttpStatusCode.Conflict)
            {
                return ClusterResourceErrors.Conflict(ResourceKinds.ConfigMap.Kind, name);
            }
            await audit.RecordAsync(ResourceAudit.Entry(workspaceId, clusterId, ResourceKinds.ConfigMap, scope, name, AuditActions.ResourceUpdate,
                new Dictionary<string, object?>
                {
                    [ResourceAudit.ViaDetail] = ResourceAudit.ViaSheet,
                    [ResourceAudit.SetDetail] = set.Keys.Order(StringComparer.Ordinal).ToList(),
                    [ResourceAudit.RemovedDetail] = remove.Order(StringComparer.Ordinal).ToList(),
                }), ct);
            return new ConfigMapDataResponse((string?)updated[Manifest.MetadataField]?[ResourceSanitizer.ResourceVersionField] ?? "",
                ClusterConfigMapValues.Of(updated));
        }, ct);
    }
}

/// <summary>Engine values → response (shared by the detail and the update).</summary>
internal static class ClusterConfigMapValues
{
    public static IReadOnlyList<ConfigMapValueResponse> Of(JsonObject configMap) =>
        ConfigMapData.Read(configMap).Select(v => new ConfigMapValueResponse(v.Name, v.Text, v.Bytes, v.Binary)).ToList();
}
