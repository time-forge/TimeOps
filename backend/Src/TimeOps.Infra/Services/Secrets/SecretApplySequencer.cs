using Microsoft.Extensions.Logging;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Secrets;
using TimeOps.Contracts.Apps;
using SecretApplyItem = TimeOps.Domains.Entities.SecretApplyItem;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Secrets;

/// <summary>Serializes <see cref="SecretApplySequencer.AdvanceAsync"/> within this process (singleton).</summary>
public sealed class SecretApplyGate : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<IDisposable> EnterAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        return new Exit(_gate);
    }

    private sealed class Exit(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }

    public void Dispose() => _gate.Dispose();
}

/// <summary>
/// Starts the next pending item of each cluster through <see cref="IAppRunService.StartApprovedAsync"/> (its locks decide whether the
/// cluster is free). The item re-runs the application's <b>current</b> last successful apply: a newer apply made since the
/// request is not rolled back. One advance at a time per process (<see cref="SecretApplyGate"/>); an item started twice by
/// two processes would only apply the same snapshot again.
/// </summary>
public sealed class SecretApplySequencer(
    IWorkspaceSecretRepository secrets,
    IAppRepository apps,
    IAppRunService runs,
    IEnvironmentRepository environments,
    SecretApplyGate gate,
    ILogger<SecretApplySequencer> logger) : ISecretApplySequencer
{
    public async Task AdvanceAsync(CancellationToken ct)
    {
        using var entered = await gate.EnterAsync(ct);
        foreach (var clusterId in await secrets.ListPendingApplyClusterIdsAsync(ct))
            await AdvanceClusterAsync(clusterId, ct);
    }

    /// <summary>
    /// Items of one cluster in order until one starts or the cluster is busy. <paramref name="ct"/> is checked only between
    /// items: once a start begins, it and its bookkeeping complete (a run committed without its item marked would start twice).
    /// One failing item is skipped with a reason; it never blocks the others.
    /// </summary>
    private async Task AdvanceClusterAsync(Guid clusterId, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && await secrets.FindNextPendingApplyItemAsync(clusterId, ct) is { } item)
        {
            var (workspaceId, itemId) = (item.WorkspaceId, item.Id);
            bool more;
            try
            {
                more = await AdvanceItemAsync(item);
            }
            catch (Exception error)
            {
                logger.LogError(error, "Secret apply item {ItemId} could not be started", itemId);
                more = await TrySkipAsync(workspaceId, itemId, SecretApplyReasons.NotStarted(UnexpectedStart));
            }
            if (!more) return;
        }
    }

    private const string UnexpectedStart = "an unexpected error (see the Api log).";

    /// <summary>Starts or skips the item; false when the cluster is busy now (stop for this cluster).</summary>
    private async Task<bool> AdvanceItemAsync(SecretApplyItem item)
    {
        var none = CancellationToken.None;
        var (workspaceId, itemId) = (item.WorkspaceId, item.Id);
        var app = await apps.FindAsync(workspaceId, item.AppId, none);
        var last = app is null ? null : await apps.FindLastSuccessfulApplyAsync(workspaceId, item.AppId, none);
        var skip = app is null ? SecretApplyReasons.AppNotFound
            : last is null ? SecretApplyReasons.NeverApplied
            : app.InventoryCount == 0 ? SecretApplyReasons.NotDeployed
            : null;
        if (skip is not null)
        {
            item.Skip(skip);
            await secrets.SaveChangesAsync(none);
            return true;
        }

        // The user picked this application in "save and apply" (protected ones are unchecked there by default): that choice
        // is the confirmation a protected environment asks for.
        var environment = app!.EnvironmentId is { } environmentId ? await environments.FindAsync(workspaceId, environmentId, none) : null;
        var started = await runs.StartApprovedAsync(workspaceId, item.AppId, new StartAppRunRequest(AppRunMode.Apply, last!.Id, environment?.Name),
            item.CreatedBy, none);
        // A failed start may have cleared the change tracker: work on a fresh copy of the item.
        var current = await secrets.FindApplyItemAsync(workspaceId, itemId, none);
        if (current is null) return true;
        if (started.IsSuccess)
        {
            current.Started(started.Value.Id);
            await secrets.SaveChangesAsync(none);
            logger.LogInformation("Secret apply item {ItemId} started application run {RunId}", itemId, started.Value.Id);
            return false; // the cluster is busy now
        }
        var error = started.Errors.OfType<AppError>().FirstOrDefault();
        if (error?.Code is AppErrors.Codes.ClusterBusy or AppErrors.Codes.ServerBusy) return false; // stays pending
        current.Skip(SecretApplyReasons.NotStarted(error?.Message ?? started.Errors[0].Message));
        await secrets.SaveChangesAsync(none);
        return true;
    }

    /// <summary>Marks the item skipped; false (stop for this cluster) when even that fails, so a broken item cannot loop.</summary>
    private async Task<bool> TrySkipAsync(Guid workspaceId, Guid itemId, string reason)
    {
        try
        {
            if (await secrets.FindApplyItemAsync(workspaceId, itemId, CancellationToken.None) is not { } item) return true;
            item.Skip(reason);
            await secrets.SaveChangesAsync(CancellationToken.None);
            return true;
        }
        catch (Exception error)
        {
            logger.LogError(error, "Secret apply item {ItemId} could not be marked skipped", itemId);
            return false;
        }
    }
}
