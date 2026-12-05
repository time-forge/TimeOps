using FluentResults;
using FluentValidation;
using Microsoft.Extensions.Logging;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Health;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Health;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using DomainKind = TimeOps.Domains.Entities.AppHealthKind;

namespace TimeOps.Infra.Services.Health;

public sealed class AppHealthService(
    IAppHealthRepository records,
    IWorkspaceRepository workspaces,
    IValidator<AppHealthListRequest> listValidator,
    TimeProvider time,
    ILogger<AppHealthService> logger) : IAppHealthService
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task ReportAsync(AppHealthReport report, CancellationToken ct)
    {
        try
        {
            var record = await records.FindAsync(report.WorkspaceId, report.Kind, report.AppId, ct);
            bool changed;
            if (record is null)
            {
                record = new AppHealthRecord(report.WorkspaceId, report.Kind, report.AppId, Now);
                changed = Apply(record, report);
                if (!await records.TryAddAsync(record, ct))
                {
                    // Another check (the page and the worker) added it first: update that one.
                    record = await records.FindAsync(report.WorkspaceId, report.Kind, report.AppId, ct);
                    if (record is null) return;
                    changed = Apply(record, report);
                    await records.SaveChangesAsync(ct);
                }
            }
            else
            {
                changed = Apply(record, report);
                await records.SaveChangesAsync(ct);
            }

            if (changed)
            {
                // Names only: the message may quote remote text, the values never reach the log.
                logger.LogInformation("Health of {Kind} {AppId} is now {State} ({Reason})", report.Kind, report.AppId, report.State, report.Reason);
                // TODO: send a notification (email, webhook, Slack) according to the workspace's configuration.
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Recording health must never fail the check that produced it.
            logger.LogWarning("Health of {Kind} {AppId} not recorded: {Error}", report.Kind, report.AppId, error.GetType().Name);
        }
    }

    public async Task RemoveAsync(Guid workspaceId, DomainKind kind, Guid appId, CancellationToken ct)
    {
        try
        {
            await records.DeleteAsync(workspaceId, kind, appId, ct);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Like reporting, never fails the caller; a left row is pruned by the next worker round.
            logger.LogWarning("Health of {Kind} {AppId} not removed: {Error}", kind, appId, error.GetType().Name);
        }
    }

    public async Task PruneAsync(DomainKind kind, IReadOnlyCollection<(Guid WorkspaceId, Guid AppId)> existing, CancellationToken ct)
    {
        var live = existing.ToHashSet();
        var stale = (await records.ListKeysAsync(kind, ct)).Where(k => !live.Contains((k.WorkspaceId, k.AppId))).Select(k => k.Id).ToList();
        await records.DeleteByIdsAsync(stale, ct);
    }

    public async Task<Result<IReadOnlyList<AppHealthResponse>>> ListAsync(Guid workspaceId, AppHealthListRequest request, CancellationToken ct)
    {
        var validation = await listValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var list = await records.ListAsync(workspaceId, request.ParsedKind?.ToDomain(), request.AppIds, ct);
        return list.Select(r => r.ToResponse()).ToList();
    }

    private bool Apply(AppHealthRecord record, AppHealthReport report) =>
        record.Record(report.State, report.Reason, report.Message, report.MetadataJson, Now);
}
