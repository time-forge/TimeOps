using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Secrets;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Secrets;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Kubernetes.Secrets;

using App = TimeOps.Domains.Entities.App;

namespace TimeOps.Infra.Services.Secrets;

public sealed class SecretService(
    IWorkspaceSecretRepository secrets,
    IAppRepository apps,
    IClusterRepository clusters,
    IWorkspaceRepository workspaces,
    ISecretProtector protector,
    TimeProvider time,
    IValidator<CreateSecretRequest> createValidator,
    IValidator<UpdateSecretRequest> updateValidator,
    IValidator<ApplySecretRequest> applyValidator,
    ISecretApplySequencer sequencer) : ISecretService
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<IReadOnlyList<WorkspaceSecretResponse>>> ListAsync(Guid workspaceId, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var clusterNames = await ClusterNamesAsync(workspaceId, ct);
        var result = new List<WorkspaceSecretResponse>();
        foreach (var secret in await secrets.ListAsync(workspaceId, ct))
            result.Add(secret.ToResponse(await UsagesAsync(secret, clusterNames, ct)));
        return result;
    }

    public async Task<Result<WorkspaceSecretResponse>> CreateAsync(Guid workspaceId, CreateSecretRequest request, string actor, CancellationToken ct)
    {
        var validation = await createValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var name = SecretNames.Normalize(request.Name)!;
        if (await secrets.FindByNameAsync(workspaceId, name, ct) is not null) return SecretErrors.NameTaken(name);

        var secret = new WorkspaceSecret(workspaceId, name, request.Description, Encrypt(workspaceId, request.Value), actor, Now);
        await secrets.AddAsync(secret, ct);
        await secrets.SaveChangesAsync(ct);
        return secret.ToResponse(await UsagesAsync(secret, await ClusterNamesAsync(workspaceId, ct), ct));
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
        return secret.ToResponse(await UsagesAsync(secret, await ClusterNamesAsync(workspaceId, ct), ct));
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid secretId, CancellationToken ct)
    {
        var secret = await secrets.FindAsync(workspaceId, secretId, ct);
        if (secret is null) return SecretErrors.NotFound(secretId);
        var users = await apps.ListUsingSecretAsync(workspaceId, secret.Name, ct);
        if (users.Count > 0) return SecretErrors.InUse(secret.Name, users.Select(a => a.Name));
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
            var (app, last, reason) = await ApplyTargetAsync(workspaceId, secret.Name, appId, seen, ct);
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
    private async Task<(App? App, AppRun? LastApply, string? Reason)> ApplyTargetAsync(Guid workspaceId, string secretName, Guid appId,
        HashSet<Guid> seen, CancellationToken ct)
    {
        if (!seen.Add(appId)) return (null, null, SecretApplyReasons.Duplicate);
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return (null, null, SecretApplyReasons.AppNotFound);
        if (!app.SecretRefs().Contains(secretName, StringComparer.Ordinal)) return (app, null, SecretApplyReasons.NotUsing);
        if (await apps.FindLastSuccessfulApplyAsync(workspaceId, appId, ct) is not { } last) return (app, null, SecretApplyReasons.NeverApplied);
        return app.InventoryCount == 0 ? (app, null, SecretApplyReasons.NotDeployed) : (app, last, null);
    }

    private string Encrypt(Guid workspaceId, string value) =>
        protector.Encrypt(value, new SecretScope(workspaceId, SecretPurposes.WorkspaceSecret));

    /// <summary>Applications referencing the secret and the version their last successful apply used.</summary>
    private async Task<IReadOnlyList<SecretUsageResponse>> UsagesAsync(WorkspaceSecret secret, IReadOnlyDictionary<Guid, string> clusterNames,
        CancellationToken ct)
    {
        var result = new List<SecretUsageResponse>();
        foreach (var app in await apps.ListUsingSecretAsync(secret.WorkspaceId, secret.Name, ct))
        {
            var last = await apps.FindLastSuccessfulApplyAsync(secret.WorkspaceId, app.Id, ct);
            int? applied = SecretVersions.Read(last?.SecretVersionsJson).TryGetValue(secret.Name, out var v) ? v : null;
            result.Add(new SecretUsageResponse(app.Id, app.Name, clusterNames.GetValueOrDefault(app.ClusterId), applied));
        }
        return result;
    }

    private async Task<IReadOnlyDictionary<Guid, string>> ClusterNamesAsync(Guid workspaceId, CancellationToken ct) =>
        (await clusters.ListAsync(workspaceId, ct)).ToDictionary(c => c.Id, c => c.Name);
}
