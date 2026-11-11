using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.ClusterResources;
using TimeOps.Contracts.ClusterResources;
using TimeOps.Domains.Repositories;
using TimeOps.Kubernetes.Resources;

namespace TimeOps.Infra.Services.ClusterResources;

/// <summary>Reads pod logs and hands them to the caller; the text is never logged or stored.</summary>
public sealed class PodLogService(
    IClusterRepository clusters,
    IClusterConnector connector,
    IValidator<PodLogRequest> validator) : IPodLogService
{
    public async Task<Result<PodLogResponse>> ReadAsync(Guid workspaceId, Guid clusterId, string ns, string pod, PodLogRequest request, CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (string.IsNullOrWhiteSpace(ns)) return ClusterResourceErrors.NamespaceRequired(ResourceKinds.Pod.Kind);
        var options = new PodLogOptions(string.IsNullOrWhiteSpace(request.Container) ? null : request.Container.Trim(),
            request.TailLines ?? PodLogs.DefaultTailLines, request.SinceSeconds, request.Previous, request.Timestamps);

        return await ClusterApiCalls.RunAsync<PodLogResponse>(clusters, connector, workspaceId, clusterId, async (session, _) =>
        {
            var text = await session.Rest.GetTextAsync(PodLogs.Path(ns.Trim(), pod, options), ct);
            return text is null ? ClusterResourceErrors.NotFound(ResourceKinds.Pod.Kind, ns, pod) : new PodLogResponse(text);
        }, ct);
    }
}
