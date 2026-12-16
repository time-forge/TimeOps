using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.SecretGroups;
using TimeOps.Application.Features.Secrets;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Application.Services;
using TimeOps.Contracts.Secrets;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Kubernetes.Secrets;

using App = TimeOps.Domains.Entities.App;

namespace TimeOps.Infra.Services.Secrets;

public sealed class SecretService(
    IWorkspaceSecretRepository secrets,
    ISecretGroupRepository groups,
    ISecretResolutionService resolution,
    IAppRepository apps,
    IDockerAppRepository dockerApps,
    IClusterRepository clusters,
    IEnvironmentRepository environments,
    IWorkspaceRepository workspaces,
    ISecretProtector protector,
    TimeProvider time,
    IValidator<CreateSecretRequest> createValidator,
    IValidator<UpdateSecretRequest> updateValidator,
    IValidator<ApplySecretRequest> applyValidator,
    ISecretApplySequencer sequencer,
    IWorkspaceAccessService access) : ISecretService
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<IReadOnlyList<WorkspaceSecretResponse>>> ListAsync(Guid workspaceId, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var clusterNames = await ClusterNamesAsync(workspaceId, ct);
        var groupNames = await GroupNamesAsync(workspaceId, ct);
        var result = new List<WorkspaceSecretResponse>();
        foreach (var secret in await secrets.ListAsync(workspaceId, ct))
            result.Add(secret.ToResponse(await UsagesAsync(secret, clusterNames, ct), groupNames.GetValueOrDefault(secret.GroupId, string.Empty)));
        return result;
    }

    public async Task<Result<WorkspaceSecretResponse>> CreateAsync(Guid workspaceId, CreateSecretRequest request, string actor, CancellationToken ct)
    {
        var validation = await createValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        // No group = the default group, whose id is the workspace id.
        var groupId = request.GroupId ?? workspaceId;
        var group = await groups.FindAsync(workspaceId, groupId, ct);
        if (group is null) return SecretGroupErrors.NotFound(groupId);
        var name = SecretNames.Normalize(request.Name)!;
        if (await secrets.FindByNameAsync(workspaceId, groupId, name, ct) is not null) return SecretErrors.NameTaken(name, group.Name);

        var secret = new WorkspaceSecret(workspaceId, groupId, name, request.Description, Encrypt(workspaceId, request.Value), actor, Now);
        await secrets.AddAsync(secret, ct);
        await secrets.SaveChangesAsync(ct);
        return secret.ToResponse(await UsagesAsync(secret, await ClusterNamesAsync(workspaceId, ct), ct), group.Name);
    }

    public async Task<Result<WorkspaceSecretResponse>> UpdateAsync(Guid workspaceId, Guid secretId, UpdateSecretRequest request, string actor,
        CancellationToken ct)
    {
        var validation = await updateValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var secret = await secrets.FindAsync(workspaceId, secretId, ct);
        if (secret is null) return SecretErrors.NotFound(secretId);

        if (request.Value is not null) secret.SetValue(Encrypt(workspaceId, request.Value), actor, Now);
        if (request.Description != secret.Description) secret.SetDescription(request.Description, actor, Now);
        await secrets.SaveChangesAsync(ct);
        return secret.ToResponse(await UsagesAsync(secret, await ClusterNamesAsync(workspaceId, ct), ct),
            (await GroupNamesAsync(workspaceId, ct)).GetValueOrDefault(secret.GroupId, string.Empty));
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid secretId, CancellationToken ct)
    {
        var secret = await secrets.FindAsync(workspaceId, secretId, ct);
        if (secret is null) return SecretErrors.NotFound(secretId);
        var users = (await ResolvingAppsAsync(secret, ct)).Select(a => a.Name)
            .Concat((await ResolvingDockerAppsAsync(secret, ct)).Select(a => a.Name)).ToList();
        if (users.Count > 0) return SecretErrors.InUse(secret.Name, users);
        secrets.Delete(secret);
        await secrets.SaveChangesAsync(ct);
        return Result.Ok();
    }

    public async Task<Result<IReadOnlyList<SecretApplyResultResponse>>> ApplyAsync(Guid workspaceId, Guid secretId, ApplySecretRequest request,
        string actor, CancellationToken ct)
    {
        var validation = await applyValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var secret = await secrets.FindAsync(workspaceId, secretId, ct);
        if (secret is null) return SecretErrors.NotFound(secretId);

        // Request order = apply order within a cluster; every item of one request shares its creation time.
        var now = Now;
        var rows = new List<(Guid AppId, string? AppName, SecretApplyItem? Item, string? Reason)>();
        var seen = new HashSet<Guid>();
        foreach (var appId in request.AppIds)
        {
            var (app, last, reason) = await ApplyTargetAsync(workspaceId, secret, appId, seen, ct);
            if (app is null || last is null)
            {
                rows.Add((appId, app?.Name, null, reason));
                continue;
            }
            var item = new SecretApplyItem(workspaceId, secret.Id, appId, app.ClusterId, last.Id, rows.Count, actor, now);
            secrets.AddApplyItem(item);
            rows.Add((appId, app.Name, item, null));
        }
        await secrets.SaveChangesAsync(ct);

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
            var item = await secrets.FindApplyItemAsync(workspaceId, row.Item.Id, ct);
            result.Add(new SecretApplyResultResponse(row.AppId, row.AppName, item?.Status.ToContract() ?? SecretApplyItemStatus.Pending, item?.RunId,
                item?.Reason));
        }
        return result;
    }

    /// <summary>The application and its last successful apply, or why it is skipped.</summary>
    private async Task<(App? App, AppRun? LastApply, string? Reason)> ApplyTargetAsync(Guid workspaceId, WorkspaceSecret secret, Guid appId,
        HashSet<Guid> seen, CancellationToken ct)
    {
        if (!seen.Add(appId)) return (null, null, SecretApplyReasons.Duplicate);
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return (null, null, SecretApplyReasons.AppNotFound);
        // Here, not when the run starts: the sequencer may start it later, for nobody in particular.
        if ((await access.RequireEnvironmentAsync(workspaceId, app.EnvironmentId, ct)).IsFailed)
            return (app, null, SecretApplyReasons.ProtectedEnvironment);
        // Using = it resolves this very secret (its name from this group), not merely a secret of the same name. The re-run
        // is the last successful apply's snapshot, so its groups decide (the application's current groups before any apply).
        var last = await apps.FindLastSuccessfulApplyAsync(workspaceId, appId, ct);
        if (!await resolution.ResolvesFromAsync(app, last?.SecretGroupIds() ?? app.SecretGroupIds(), secret.Name, secret.GroupId, ct))
            return (app, null, SecretApplyReasons.NotUsing);
        if (last is null) return (app, null, SecretApplyReasons.NeverApplied);
        return app.InventoryCount == 0 ? (app, null, SecretApplyReasons.NotDeployed) : (app, last, null);
    }

    private string Encrypt(Guid workspaceId, string value) =>
        protector.Encrypt(value, new SecretScope(workspaceId, SecretPurposes.WorkspaceSecret));

    /// <summary>Applications resolving the secret, and the version of this secret their last successful apply used.</summary>
    private async Task<IReadOnlyList<SecretUsageResponse>> UsagesAsync(WorkspaceSecret secret, IReadOnlyDictionary<Guid, string> clusterNames,
        CancellationToken ct)
    {
        var result = new List<SecretUsageResponse>();
        var labels = (await environments.ListAsync(secret.WorkspaceId, ct)).ToDictionary(e => e.Id);
        foreach (var app in await ResolvingAppsAsync(secret, ct))
        {
            var last = await apps.FindLastSuccessfulApplyAsync(secret.WorkspaceId, app.Id, ct);
            int? applied = SecretVersions.Read(last?.SecretVersionsJson, secret.WorkspaceId).TryGetValue(secret.Name, out var used)
                           && used.GroupId == secret.GroupId ? used.Version : null;
            result.Add(new SecretUsageResponse(app.Id, app.Name, clusterNames.GetValueOrDefault(app.ClusterId), applied,
                (app.EnvironmentId is { } id ? labels.GetValueOrDefault(id) : null).ToAppEnvironment()));
        }
        return result;
    }

    /// <summary>
    /// Applications that reference the name and resolve it to this secret, with their current groups or with the groups
    /// of their last successful apply (what "Save and apply" re-runs): deleting it would break either.
    /// </summary>
    private async Task<IReadOnlyList<App>> ResolvingAppsAsync(WorkspaceSecret secret, CancellationToken ct)
    {
        var result = new List<App>();
        foreach (var app in await apps.ListUsingSecretAsync(secret.WorkspaceId, secret.Name, ct))
        {
            if (await resolution.ResolvesFromAsync(app, app.SecretGroupIds(), secret.Name, secret.GroupId, ct)
                || await apps.FindLastSuccessfulApplyAsync(secret.WorkspaceId, app.Id, ct) is { } last
                && await resolution.ResolvesFromAsync(app, last.SecretGroupIds(), secret.Name, secret.GroupId, ct))
                result.Add(app);
        }
        return result;
    }

    /// <summary>Docker applications whose compose file references the name and whose groups resolve it to this secret.</summary>
    private async Task<IReadOnlyList<DockerApp>> ResolvingDockerAppsAsync(WorkspaceSecret secret, CancellationToken ct)
    {
        var result = new List<DockerApp>();
        foreach (var app in await dockerApps.ListUsingSecretAsync(secret.WorkspaceId, secret.Name, ct))
        {
            var found = (await resolution.ResolveAsync(secret.WorkspaceId, app.SecretGroupIds(), [secret.Name], ct)).Found;
            if (found.TryGetValue(secret.Name, out var resolved) && resolved.Id == secret.Id) result.Add(app);
        }
        return result;
    }

    private async Task<IReadOnlyDictionary<Guid, string>> GroupNamesAsync(Guid workspaceId, CancellationToken ct) =>
        (await groups.ListAsync(workspaceId, ct)).ToDictionary(g => g.Id, g => g.Name);

    private async Task<IReadOnlyDictionary<Guid, string>> ClusterNamesAsync(Guid workspaceId, CancellationToken ct) =>
        (await clusters.ListAsync(workspaceId, ct)).ToDictionary(c => c.Id, c => c.Name);
}
