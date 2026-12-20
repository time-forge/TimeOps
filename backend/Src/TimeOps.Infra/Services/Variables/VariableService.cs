using FluentResults;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.SecretGroups;
using TimeOps.Application.Features.Secrets;
using TimeOps.Application.Features.Variables;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Application.Services;
using TimeOps.Contracts.Secrets;
using TimeOps.Contracts.Variables;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Kubernetes.Secrets;

using App = TimeOps.Domains.Entities.App;

namespace TimeOps.Infra.Services.Variables;

public sealed class VariableService(
    IWorkspaceVariableRepository variables,
    IWorkspaceSecretRepository applyItems,
    ISecretGroupRepository groups,
    IVariableResolutionService resolution,
    IAppRepository apps,
    IDockerAppRepository dockerApps,
    IClusterRepository clusters,
    IDockerHostRepository dockerHosts,
    IEnvironmentRepository environments,
    IWorkspaceRepository workspaces,
    IAuditService audit,
    TimeProvider time,
    IValidator<CreateVariableRequest> createValidator,
    IValidator<UpdateVariableRequest> updateValidator,
    IValidator<ApplyVariableRequest> applyValidator,
    ISecretApplySequencer sequencer,
    IWorkspaceAccessService access) : IVariableService
{
    private const string TargetType = "WorkspaceVariable";
    private const string GroupDetail = "group";
    private const string ValueChangedDetail = "value_changed";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<IReadOnlyList<WorkspaceVariableResponse>>> ListAsync(Guid workspaceId, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var names = await LoadNamesAsync(workspaceId, ct);
        var result = new List<WorkspaceVariableResponse>();
        foreach (var variable in await variables.ListAsync(workspaceId, ct)) result.Add(await ToResponseAsync(variable, names, ct));
        return result;
    }

    public async Task<Result<WorkspaceVariableResponse>> CreateAsync(Guid workspaceId, CreateVariableRequest request, string actor, CancellationToken ct)
    {
        var validation = await createValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        // No group = the default group, whose id is the workspace id.
        var groupId = request.GroupId ?? workspaceId;
        var group = await groups.FindAsync(workspaceId, groupId, ct);
        if (group is null) return SecretGroupErrors.NotFound(groupId);
        var name = SecretNames.Normalize(request.Name)!;
        if (await variables.FindByNameAsync(workspaceId, groupId, name, ct) is not null) return VariableErrors.NameTaken(name, group.Name);

        var variable = new WorkspaceVariable(workspaceId, groupId, name, request.Description, request.Value, actor, Now);
        await variables.AddAsync(variable, ct);
        await variables.SaveChangesAsync(ct);
        var names = await LoadNamesAsync(workspaceId, ct);
        await RecordAsync(variable, AuditActions.VariableCreate, names, null, ct);
        return await ToResponseAsync(variable, names, ct);
    }

    public async Task<Result<WorkspaceVariableResponse>> UpdateAsync(Guid workspaceId, Guid variableId, UpdateVariableRequest request, string actor,
        CancellationToken ct)
    {
        var validation = await updateValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var variable = await variables.FindAsync(workspaceId, variableId, ct);
        if (variable is null) return VariableErrors.NotFound(variableId);

        var valueChanged = request.Value is not null && request.Value != variable.Value;
        if (valueChanged) variable.SetValue(request.Value!, actor, Now);
        if (request.Description != variable.Description) variable.SetDescription(request.Description, actor, Now);
        await variables.SaveChangesAsync(ct);
        var names = await LoadNamesAsync(workspaceId, ct);
        await RecordAsync(variable, AuditActions.VariableUpdate, names, valueChanged, ct);
        return await ToResponseAsync(variable, names, ct);
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid variableId, CancellationToken ct)
    {
        var variable = await variables.FindAsync(workspaceId, variableId, ct);
        if (variable is null) return VariableErrors.NotFound(variableId);
        var users = (await ResolvingAppsAsync(variable, ct)).Select(u => u.App.Name)
            .Concat((await ResolvingDockerAppsAsync(variable, ct)).Select(u => u.App.Name)).ToList();
        if (users.Count > 0) return VariableErrors.InUse(variable.Name, users);
        var names = await LoadNamesAsync(workspaceId, ct);
        variables.Delete(variable);
        await variables.SaveChangesAsync(ct);
        await RecordAsync(variable, AuditActions.VariableDelete, names, null, ct);
        return Result.Ok();
    }

    public async Task<Result<IReadOnlyList<SecretApplyResultResponse>>> ApplyAsync(Guid workspaceId, Guid variableId, ApplyVariableRequest request,
        string actor, CancellationToken ct)
    {
        var validation = await applyValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var variable = await variables.FindAsync(workspaceId, variableId, ct);
        if (variable is null) return VariableErrors.NotFound(variableId);

        // Request order = apply order within a cluster; every item of one request shares its creation time.
        var now = Now;
        var rows = new List<(Guid AppId, string? AppName, SecretApplyItem? Item, string? Reason)>();
        var seen = new HashSet<Guid>();
        foreach (var appId in request.AppIds)
        {
            var (app, last, reason) = await ApplyTargetAsync(variable, appId, seen, ct);
            var item = app is null || last is null
                ? null
                : SecretApplyItem.ForVariable(workspaceId, variable.Id, appId, app.ClusterId, last.Id, rows.Count, actor, now);
            if (item is not null) applyItems.AddApplyItem(item);
            rows.Add((appId, app?.Name, item, reason));
        }
        await applyItems.SaveChangesAsync(ct);

        // The items are stored: starting them must not stop halfway when the client disconnects.
        await sequencer.AdvanceAsync(CancellationToken.None);
        var result = new List<SecretApplyResultResponse>();
        foreach (var row in rows)
        {
            if (row.Item is null)
            {
                result.Add(new SecretApplyResultResponse(row.AppId, row.AppName, SecretApplyItemStatus.Skipped, null, row.Reason));
                continue;
            }
            // The sequencer worked on its own tracked copies: read the item's state back.
            var item = await applyItems.FindApplyItemAsync(workspaceId, row.Item.Id, ct);
            result.Add(new SecretApplyResultResponse(row.AppId, row.AppName, item?.Status.ToContract() ?? SecretApplyItemStatus.Pending, item?.RunId,
                item?.Reason));
        }
        return result;
    }

    /// <summary>The application and its last successful apply, or why it is skipped (the rules of a secret's "Save and apply").</summary>
    private async Task<(App? App, AppRun? LastApply, string? Reason)> ApplyTargetAsync(WorkspaceVariable variable, Guid appId, HashSet<Guid> seen,
        CancellationToken ct)
    {
        if (!seen.Add(appId)) return (null, null, SecretApplyReasons.Duplicate);
        var app = await apps.FindAsync(variable.WorkspaceId, appId, ct);
        if (app is null) return (null, null, SecretApplyReasons.AppNotFound);
        // Here, not when the run starts: the sequencer may start it later, for nobody in particular.
        if ((await access.RequireEnvironmentAsync(variable.WorkspaceId, app.EnvironmentId, ct)).IsFailed)
            return (app, null, SecretApplyReasons.ProtectedEnvironment);
        // The re-run is the last successful apply's snapshot, so its groups decide (the current ones before any apply).
        var last = await apps.FindLastSuccessfulApplyAsync(variable.WorkspaceId, appId, ct);
        if (!app.VariableRefs().Contains(variable.Name, StringComparer.Ordinal)
            || !await ResolvesAsync(variable, last?.SecretGroupIds() ?? app.SecretGroupIds(), ct))
            return (app, null, SecretApplyReasons.VariableNotUsing);
        if (last is null) return (app, null, SecretApplyReasons.NeverApplied);
        return app.InventoryCount == 0 ? (app, null, SecretApplyReasons.NotDeployed) : (app, last, null);
    }

    /// <summary>Display names of what a response mentions, loaded once per request.</summary>
    private sealed record Names(IReadOnlyDictionary<Guid, string> Groups, IReadOnlyDictionary<Guid, string> Clusters,
        IReadOnlyDictionary<Guid, string> DockerHosts, IReadOnlyDictionary<Guid, AppEnvironment> Environments);

    private async Task<Names> LoadNamesAsync(Guid workspaceId, CancellationToken ct) => new(
        (await groups.ListAsync(workspaceId, ct)).ToDictionary(g => g.Id, g => g.Name),
        (await clusters.ListAsync(workspaceId, ct)).ToDictionary(c => c.Id, c => c.Name),
        (await dockerHosts.ListAsync(workspaceId, ct)).ToDictionary(h => h.Id, h => h.Name),
        (await environments.ListAsync(workspaceId, ct)).ToDictionary(e => e.Id));

    private async Task<WorkspaceVariableResponse> ToResponseAsync(WorkspaceVariable variable, Names names, CancellationToken ct)
    {
        var usedBy = (await ResolvingAppsAsync(variable, ct)).Select(u => new VariableUsageResponse(u.App.Id, u.App.Name, VariableUsageRuntime.Cluster,
                names.Clusters.GetValueOrDefault(u.App.ClusterId), AppliedValue(variable, u.LastApply?.VariableValuesJson),
                Environment(names, u.App.EnvironmentId)))
            .Concat((await ResolvingDockerAppsAsync(variable, ct)).Select(u => new VariableUsageResponse(u.App.Id, u.App.Name, VariableUsageRuntime.Docker,
                names.DockerHosts.GetValueOrDefault(u.App.DockerHostId), AppliedValue(variable, u.LastApply?.VariableValuesJson),
                Environment(names, u.App.EnvironmentId))));
        return variable.ToResponse([.. usedBy], names.Groups.GetValueOrDefault(variable.GroupId, string.Empty));
    }

    private static TimeOps.Contracts.Apps.AppEnvironmentResponse? Environment(Names names, Guid? environmentId) =>
        (environmentId is { } id ? names.Environments.GetValueOrDefault(id) : null).ToAppEnvironment();

    private static string? AppliedValue(WorkspaceVariable variable, string? valuesJson) =>
        VariableValues.Read(valuesJson).TryGetValue(variable.Name, out var used) && used.GroupId == variable.GroupId ? used.Value : null;

    /// <summary>
    /// Applications that reference the name and resolve it to this variable, with their current groups or with the groups of
    /// their last successful apply (what "Save and apply" re-runs): deleting it would break either.
    /// </summary>
    private async Task<IReadOnlyList<(App App, AppRun? LastApply)>> ResolvingAppsAsync(WorkspaceVariable variable, CancellationToken ct)
    {
        var result = new List<(App, AppRun?)>();
        foreach (var app in await apps.ListUsingVariableAsync(variable.WorkspaceId, variable.Name, ct))
        {
            var last = await apps.FindLastSuccessfulApplyAsync(variable.WorkspaceId, app.Id, ct);
            if (await ResolvesAsync(variable, app.SecretGroupIds(), ct) || last is not null && await ResolvesAsync(variable, last.SecretGroupIds(), ct))
                result.Add((app, last));
        }
        return result;
    }

    /// <summary>The same for Docker applications.</summary>
    private async Task<IReadOnlyList<(DockerApp App, DockerAppRun? LastApply)>> ResolvingDockerAppsAsync(WorkspaceVariable variable, CancellationToken ct)
    {
        var result = new List<(DockerApp, DockerAppRun?)>();
        foreach (var app in await dockerApps.ListUsingVariableAsync(variable.WorkspaceId, variable.Name, ct))
        {
            var last = await dockerApps.FindLastSuccessfulApplyAsync(variable.WorkspaceId, app.Id, ct);
            if (await ResolvesAsync(variable, app.SecretGroupIds(), ct) || last is not null && await ResolvesAsync(variable, last.SecretGroupIds(), ct))
                result.Add((app, last));
        }
        return result;
    }

    private async Task<bool> ResolvesAsync(WorkspaceVariable variable, IReadOnlyList<Guid> groupIds, CancellationToken ct) =>
        (await resolution.ResolveAsync(variable.WorkspaceId, groupIds, [variable.Name], ct)).Found.TryGetValue(variable.Name, out var resolved)
        && resolved.Id == variable.Id;

    /// <summary>Names and "changed or not" only: the runs record the values that were applied.</summary>
    private Task RecordAsync(WorkspaceVariable variable, string action, Names names, bool? valueChanged, CancellationToken ct)
    {
        var details = new Dictionary<string, object?> { [GroupDetail] = names.Groups.GetValueOrDefault(variable.GroupId) };
        if (valueChanged is { } changed) details[ValueChangedDetail] = changed;
        return audit.RecordAsync(new AuditEntry(variable.WorkspaceId, AuditCategory.WorkspaceSecret, action, AuditOutcome.Succeeded, TargetType,
            variable.Id.ToString(), variable.Name, null, details), ct);
    }
}
