using FluentResults;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Environments;
using TimeOps.Application.Features.VariableGroups;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Application.Services;
using TimeOps.Contracts.VariableGroups;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.VariableGroups;

public sealed class VariableGroupService(
    IVariableGroupRepository groups,
    IWorkspaceSecretRepository secrets,
    IWorkspaceVariableRepository variables,
    IAppRepository apps,
    IDockerAppRepository dockerApps,
    IClusterRepository clusters,
    IEnvironmentRepository environments,
    IWorkspaceRepository workspaces,
    IAuditService audit,
    TimeProvider time,
    IValidator<CreateVariableGroupRequest> createValidator,
    IValidator<UpdateVariableGroupRequest> updateValidator) : IVariableGroupService
{
    private const string TargetType = "VariableGroup";
    private const string DescriptionDetail = "description";
    private const string ScopesDetail = "scopes";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<IReadOnlyList<VariableGroupResponse>>> ListAsync(Guid workspaceId, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var clusterNames = await ClusterNamesAsync(workspaceId, ct);
        var environmentNames = await EnvironmentNamesAsync(workspaceId, ct);
        var counts = await secrets.CountByGroupAsync(workspaceId, ct);
        var variableCounts = await variables.CountByGroupAsync(workspaceId, ct);
        var result = new List<VariableGroupResponse>();
        foreach (var group in await groups.ListAsync(workspaceId, ct))
            result.Add(group.ToResponse(counts.GetValueOrDefault(group.Id), variableCounts.GetValueOrDefault(group.Id),
                await UsagesAsync(workspaceId, group.Id, clusterNames, ct), clusterNames, environmentNames));
        return result;
    }

    public async Task<Result<VariableGroupResponse>> CreateAsync(Guid workspaceId, CreateVariableGroupRequest request, string actor, CancellationToken ct)
    {
        var validation = await createValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        if (await groups.NameExistsAsync(workspaceId, request.Name, ct)) return VariableGroupErrors.NameTaken(request.Name);
        var clusterNames = await ClusterNamesAsync(workspaceId, ct);
        if (UnknownCluster(request.Scopes, clusterNames) is { } unknown) return VariableGroupErrors.ClusterUnknown(unknown);
        if (UnknownEnvironment(request.Scopes, await EnvironmentNamesAsync(workspaceId, ct)) is { } unknownEnvironment)
            return EnvironmentErrors.NotFound(unknownEnvironment);

        var group = new VariableGroup(workspaceId, request.Name, request.Description, request.Scopes.ToScopes(), actor, Now);
        await groups.AddAsync(group, ct);
        await groups.SaveChangesAsync(ct);
        await RecordAsync(group, AuditActions.VariableGroupCreate, ScopeDetails(group), ct);
        return group.ToResponse(0, 0, [], clusterNames, await EnvironmentNamesAsync(workspaceId, ct));
    }

    public async Task<Result<VariableGroupResponse>> UpdateAsync(Guid workspaceId, Guid groupId, UpdateVariableGroupRequest request, string actor,
        CancellationToken ct)
    {
        var validation = await updateValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var group = await groups.FindAsync(workspaceId, groupId, ct);
        if (group is null) return VariableGroupErrors.NotFound(groupId);
        var clusterNames = await ClusterNamesAsync(workspaceId, ct);
        if (UnknownCluster(request.Scopes, clusterNames) is { } unknown) return VariableGroupErrors.ClusterUnknown(unknown);
        if (UnknownEnvironment(request.Scopes, await EnvironmentNamesAsync(workspaceId, ct)) is { } unknownEnvironment)
            return EnvironmentErrors.NotFound(unknownEnvironment);

        // Narrowing must not strand an attached application: it would fail on its next run.
        // Null keeps the scopes: an omitted field must never turn a restricted group into one usable anywhere.
        var scopes = request.Scopes is null
            ? group.Scopes.Select(s => (s.ClusterId, s.NamespacePattern, s.EnvironmentId)).ToList()
            : request.Scopes.ToScopes().ToList();
        var attached = await apps.ListAttachingGroupAsync(workspaceId, groupId, ct);
        var excluded = attached.Where(a => !VariableGroup.ScopesAllow(scopes, a.ClusterId, a.Namespace, a.EnvironmentId)).Select(a => a.Name).ToList();
        // Docker applications attach only groups without scopes (Docker host scopes come later): any scope excludes them.
        if (scopes.Count > 0) excluded.AddRange((await dockerApps.ListAttachingGroupAsync(workspaceId, groupId, ct)).Select(a => a.Name));
        if (excluded.Count > 0) return VariableGroupErrors.ScopeExcludesApps(group.Name, excluded);

        var descriptionChanged = group.Description != (string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim());
        group.Update(request.Description, scopes, actor, Now);
        await groups.SaveChangesAsync(ct);
        var details = ScopeDetails(group);
        details[DescriptionDetail] = descriptionChanged;
        await RecordAsync(group, AuditActions.VariableGroupUpdate, details, ct);
        return group.ToResponse((await secrets.CountByGroupAsync(workspaceId, ct)).GetValueOrDefault(group.Id),
            (await variables.CountByGroupAsync(workspaceId, ct)).GetValueOrDefault(group.Id),
            await UsagesAsync(workspaceId, group.Id, clusterNames, ct), clusterNames, await EnvironmentNamesAsync(workspaceId, ct));
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid groupId, CancellationToken ct)
    {
        var group = await groups.FindAsync(workspaceId, groupId, ct);
        if (group is null) return VariableGroupErrors.NotFound(groupId);
        if (group.IsDefault) return VariableGroupErrors.Default;
        var secretCount = (await secrets.CountByGroupAsync(workspaceId, ct)).GetValueOrDefault(groupId);
        var variableCount = (await variables.CountByGroupAsync(workspaceId, ct)).GetValueOrDefault(groupId);
        if (secretCount + variableCount > 0) return VariableGroupErrors.NotEmpty(group.Name, secretCount, variableCount);
        var attachedBy = (await apps.ListAttachingGroupAsync(workspaceId, groupId, ct)).Select(a => a.Name)
            .Concat((await dockerApps.ListAttachingGroupAsync(workspaceId, groupId, ct)).Select(a => a.Name)).ToList();
        if (attachedBy.Count > 0) return VariableGroupErrors.InUse(group.Name, attachedBy);
        groups.Delete(group);
        await groups.SaveChangesAsync(ct);
        await RecordAsync(group, AuditActions.VariableGroupDelete, null, ct);
        return Result.Ok();
    }

    private async Task<IReadOnlyList<VariableGroupUsageResponse>> UsagesAsync(Guid workspaceId, Guid groupId, IReadOnlyDictionary<Guid, string> clusterNames,
        CancellationToken ct) =>
        [.. (await apps.ListAttachingGroupAsync(workspaceId, groupId, ct))
            .Select(a => new VariableGroupUsageResponse(a.Id, a.Name, a.Namespace, clusterNames.GetValueOrDefault(a.ClusterId)))];

    private static Guid? UnknownEnvironment(IReadOnlyList<VariableGroupScopeRequest>? scopes, IReadOnlyDictionary<Guid, string> environmentNames) =>
        scopes?.Select(s => s.EnvironmentId).FirstOrDefault(id => id is { } value && !environmentNames.ContainsKey(value));

    private static Guid? UnknownCluster(IReadOnlyList<VariableGroupScopeRequest>? scopes, IReadOnlyDictionary<Guid, string> clusterNames) =>
        scopes?.Select(s => s.ClusterId).FirstOrDefault(id => id is { } value && !clusterNames.ContainsKey(value));

    /// <summary>The scopes as names and patterns (cluster ids, not names: names can change).</summary>
    private static Dictionary<string, object?> ScopeDetails(VariableGroup group) => new()
    {
        [ScopesDetail] = group.Scopes
            .Select(s => $"{s.ClusterId?.ToString() ?? NamespacePatterns.Any}/{s.NamespacePattern}/{s.EnvironmentId?.ToString() ?? NamespacePatterns.Any}")
            .ToList(),
    };

    private Task RecordAsync(VariableGroup group, string action, IReadOnlyDictionary<string, object?>? details, CancellationToken ct) =>
        audit.RecordAsync(new AuditEntry(group.WorkspaceId, AuditCategory.WorkspaceSecret, action, AuditOutcome.Succeeded, TargetType,
            group.Id.ToString(), group.Name, null, details), ct);

    private async Task<IReadOnlyDictionary<Guid, string>> EnvironmentNamesAsync(Guid workspaceId, CancellationToken ct) =>
        (await environments.ListAsync(workspaceId, ct)).ToDictionary(e => e.Id, e => e.Name);

    private async Task<IReadOnlyDictionary<Guid, string>> ClusterNamesAsync(Guid workspaceId, CancellationToken ct) =>
        (await clusters.ListAsync(workspaceId, ct)).ToDictionary(c => c.Id, c => c.Name);
}
