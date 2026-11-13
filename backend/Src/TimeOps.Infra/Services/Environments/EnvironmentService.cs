using FluentResults;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Clusters;
using TimeOps.Application.Features.Environments;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Application.Services;
using TimeOps.Contracts.Environments;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Environments;

public sealed class EnvironmentService(
    IEnvironmentRepository environments,
    IClusterRepository clusters,
    IAppRepository apps,
    ISecretGroupRepository secretGroups,
    IWorkspaceRepository workspaces,
    IAuditService audit,
    TimeProvider time,
    IValidator<CreateEnvironmentRequest> createValidator,
    IValidator<UpdateEnvironmentRequest> updateValidator,
    IValidator<ReorderEnvironmentsRequest> reorderValidator) : IEnvironmentService
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<IReadOnlyList<EnvironmentResponse>>> ListAsync(Guid workspaceId, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        return Result.Ok(await ResponsesAsync(workspaceId, await environments.ListAsync(workspaceId, ct), ct));
    }

    public async Task<Result<EnvironmentResponse>> GetAsync(Guid workspaceId, Guid environmentId, CancellationToken ct)
    {
        var environment = await environments.FindAsync(workspaceId, environmentId, ct);
        if (environment is null) return EnvironmentErrors.NotFound(environmentId);
        return await ResponseAsync(environment, ct);
    }

    public async Task<Result<EnvironmentResponse>> CreateAsync(Guid workspaceId, CreateEnvironmentRequest request, string actor, CancellationToken ct)
    {
        var validation = await createValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        if (await environments.CountAsync(workspaceId, ct) >= AppEnvironment.MaxPerWorkspace) return EnvironmentErrors.Limit(AppEnvironment.MaxPerWorkspace);
        var name = request.Name.Trim();
        if (await environments.NameExistsAsync(workspaceId, AppEnvironment.Normalize(name), null, ct)) return EnvironmentErrors.NameTaken(name);
        var clusterCheck = await CheckClustersAsync(workspaceId, request.Rules, ct);
        if (clusterCheck.IsFailed) return clusterCheck;

        var environment = new AppEnvironment(workspaceId, name, request.Description, request.Color, request.Protected,
            await environments.MaxSortOrderAsync(workspaceId, ct) + 1, (request.Rules ?? []).ToRules(), actor, Now);
        await environments.AddAsync(environment, ct);
        await environments.SaveChangesAsync(ct);
        await audit.RecordAsync(EnvironmentAudit.Created(environment), ct);
        return await ResponseAsync(environment, ct);
    }

    public async Task<Result<EnvironmentResponse>> UpdateAsync(Guid workspaceId, Guid environmentId, UpdateEnvironmentRequest request, string actor,
        CancellationToken ct)
    {
        var validation = await updateValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var environment = await environments.FindAsync(workspaceId, environmentId, ct);
        if (environment is null) return EnvironmentErrors.NotFound(environmentId);
        var name = request.Name.Trim();
        if (await environments.NameExistsAsync(workspaceId, AppEnvironment.Normalize(name), environmentId, ct)) return EnvironmentErrors.NameTaken(name);
        var clusterCheck = await CheckClustersAsync(workspaceId, request.Rules, ct);
        if (clusterCheck.IsFailed) return clusterCheck;

        // Null keeps the rules: an omitted field must never drop them silently.
        environment.Update(name, request.Description, request.Color, request.Protected, request.Rules?.ToRules(), actor, Now);
        await environments.SaveChangesAsync(ct);
        await audit.RecordAsync(EnvironmentAudit.Updated(environment), ct);
        return await ResponseAsync(environment, ct);
    }

    public async Task<Result<IReadOnlyList<EnvironmentResponse>>> ReorderAsync(Guid workspaceId, ReorderEnvironmentsRequest request,
        CancellationToken ct)
    {
        var validation = await reorderValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var all = await environments.ListTrackedAsync(workspaceId, ct);
        if (request.Ids.Count != all.Count || request.Ids.Distinct().Count() != all.Count || request.Ids.Any(id => all.All(e => e.Id != id)))
            return EnvironmentErrors.OrderInvalid;

        for (var i = 0; i < request.Ids.Count; i++) all.Single(e => e.Id == request.Ids[i]).MoveTo(i);
        await environments.SaveChangesAsync(ct);
        await audit.RecordAsync(EnvironmentAudit.Reordered(workspaceId, request.Ids), ct);
        return Result.Ok(await ResponsesAsync(workspaceId, [.. all.OrderBy(e => e.SortOrder)], ct));
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid environmentId, CancellationToken ct)
    {
        var environment = await environments.FindAsync(workspaceId, environmentId, ct);
        if (environment is null) return EnvironmentErrors.NotFound(environmentId);
        if (await secretGroups.ListNamesScopedToEnvironmentAsync(workspaceId, environmentId, ct) is { Count: > 0 } groups)
            return EnvironmentErrors.InUse(environment.Name, groups);
        // Applications keep running, unlabelled (FK SET NULL); decided 2026-11-13.
        environments.Delete(environment);
        await environments.SaveChangesAsync(ct);
        await audit.RecordAsync(EnvironmentAudit.Deleted(environment), ct);
        return Result.Ok();
    }

    public async Task<Result<EnvironmentMatchResponse>> MatchAsync(Guid workspaceId, Guid clusterId, string @namespace, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var match = EnvironmentPlacement.Match(await environments.ListAsync(workspaceId, ct), clusterId, @namespace.Trim());
        return new EnvironmentMatchResponse(match.DefaultId, match.AllowedIds);
    }

    /// <summary>Every cluster a rule names exists in the workspace.</summary>
    private async Task<Result> CheckClustersAsync(Guid workspaceId, IReadOnlyList<EnvironmentRuleRequest>? rules, CancellationToken ct)
    {
        foreach (var clusterId in (rules ?? []).Select(r => r.ClusterId).OfType<Guid>().Distinct())
            if (await clusters.FindAsync(workspaceId, clusterId, ct) is null) return ClusterErrors.NotFound(clusterId);
        return Result.Ok();
    }

    private async Task<EnvironmentResponse> ResponseAsync(AppEnvironment environment, CancellationToken ct) =>
        (await ResponsesAsync(environment.WorkspaceId, [environment], ct))[0];

    /// <summary>Responses with cluster names, application counts and rule violations (one query each for the whole list).</summary>
    private async Task<IReadOnlyList<EnvironmentResponse>> ResponsesAsync(Guid workspaceId, IReadOnlyList<AppEnvironment> items, CancellationToken ct)
    {
        var clusterNames = (await clusters.ListAsync(workspaceId, ct)).ToDictionary(c => c.Id, c => c.Name);
        var placements = await apps.ListPlacementsAsync(workspaceId, ct);
        var all = await environments.ListAsync(workspaceId, ct);
        var labelled = placements.Where(p => p.EnvironmentId is not null).ToList();
        return
        [
            .. items.Select(environment =>
            {
                var own = labelled.Where(p => p.EnvironmentId == environment.Id).ToList();
                var violations = own.Count(p => !EnvironmentPlacement.Match(all, p.ClusterId, p.Namespace).Allows(p.EnvironmentId));
                return environment.ToResponse(clusterNames, own.Count, violations);
            }),
        ];
    }
}
