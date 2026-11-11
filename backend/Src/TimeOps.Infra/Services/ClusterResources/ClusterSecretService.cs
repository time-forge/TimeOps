using System.Net;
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
/// A cluster Secret's values for the detail sheet. Every read is an audited reveal (recorded before the values are
/// returned), every change an audited update naming keys only. Values are never logged or stored by TimeOps.
/// </summary>
public sealed class ClusterSecretService(
    IClusterRepository clusters,
    IClusterConnector connector,
    IAuditService audit,
    IValidator<UpdateSecretDataRequest> updateValidator) : IClusterSecretService
{
    public async Task<Result<SecretDataResponse>> RevealAsync(Guid workspaceId, Guid clusterId, string ns, string name, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(ns)) return ClusterResourceErrors.NamespaceRequired(ResourceKinds.Secret.Kind);
        var scope = ns.Trim();
        return await ClusterApiCalls.RunAsync<SecretDataResponse>(clusters, connector, workspaceId, clusterId, async (session, _) =>
        {
            var live = await session.Rest.GetAsync(ResourceKinds.ObjectPath(ResourceKinds.Secret, scope, name), ct);
            if (live is null) return ClusterResourceErrors.NotFound(ResourceKinds.Secret.Kind, scope, name);
            var values = SecretData.Decode(live);
            await audit.RecordAsync(ResourceAudit.Entry(workspaceId, clusterId, ResourceKinds.Secret, scope, name, AuditActions.SecretReveal,
                new Dictionary<string, object?>
                {
                    [ResourceAudit.ViaDetail] = ResourceAudit.ViaSheet,
                    [ResourceAudit.KeysDetail] = values.Select(v => v.Name).ToList(),
                }), ct);
            return Response(live, values);
        }, ct);
    }

    public async Task<Result<SecretDataResponse>> UpdateAsync(Guid workspaceId, Guid clusterId, string ns, string name,
        UpdateSecretDataRequest request, CancellationToken ct)
    {
        var validation = await updateValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (string.IsNullOrWhiteSpace(ns)) return ClusterResourceErrors.NamespaceRequired(ResourceKinds.Secret.Kind);
        var scope = ns.Trim();
        var set = request.Set ?? new Dictionary<string, string>();
        var remove = request.Remove ?? [];

        return await ClusterApiCalls.RunAsync<SecretDataResponse>(clusters, connector, workspaceId, clusterId, async (session, _) =>
        {
            var path = ResourceKinds.ObjectPath(ResourceKinds.Secret, scope, name);
            // A PATCH of a missing object answers 404 too; reading first names the object in the error.
            if (await session.Rest.GetAsync(path, ct) is null) return ClusterResourceErrors.NotFound(ResourceKinds.Secret.Kind, scope, name);
            System.Text.Json.Nodes.JsonObject updated;
            try
            {
                updated = await session.Rest.PatchAsync(path, SecretData.Patch(request.ResourceVersion, set, remove),
                    KubeRest.MergePatchContentType, ct);
            }
            catch (KubeApiException error) when (error.Status == HttpStatusCode.Conflict)
            {
                return ClusterResourceErrors.Conflict(ResourceKinds.Secret.Kind, name);
            }
            await audit.RecordAsync(ResourceAudit.Entry(workspaceId, clusterId, ResourceKinds.Secret, scope, name, AuditActions.SecretUpdate,
                new Dictionary<string, object?>
                {
                    [ResourceAudit.SetDetail] = set.Keys.Order(StringComparer.Ordinal).ToList(),
                    [ResourceAudit.RemovedDetail] = remove.Order(StringComparer.Ordinal).ToList(),
                }), ct);
            return Response(updated, SecretData.Decode(updated));
        }, ct);
    }

    private static SecretDataResponse Response(System.Text.Json.Nodes.JsonObject secret, IReadOnlyList<SecretValue> values) =>
        new((string?)secret[Manifest.MetadataField]?[ResourceSanitizer.ResourceVersionField] ?? "",
            values.Select(v => new SecretValueResponse(v.Name, v.Text, v.Bytes, v.Binary)).ToList());
}
