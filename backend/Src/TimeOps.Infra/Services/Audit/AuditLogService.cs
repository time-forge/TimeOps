using FluentResults;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Audit;
using TimeOps.Application.Features.Audit.Validators;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Audit;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Audit;

public sealed class AuditLogService(
    IAuditEventRepository events,
    IClusterRepository clusters,
    IWorkspaceRepository workspaces,
    TimeProvider time,
    IValidator<AuditEventListRequest> validator) : IAuditLogService
{
    public async Task<Result<AuditEventPageResponse>> ListAsync(Guid workspaceId, AuditEventListRequest request, CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        AuditCursor? cursor = null;
        if (request.Cursor is { } text && (cursor = AuditMappings.ParseCursor(text)) is null) return AuditErrors.CursorInvalid;

        // Always a bounded range: a missing end is now, a missing start the default span before the end.
        var to = (request.To ?? time.GetUtcNow().UtcDateTime).ToUniversalTime();
        var from = (request.From ?? to.AddDays(-AuditEventListRequestValidator.DefaultRangeDays)).ToUniversalTime();
        if ((to - from).TotalDays > AuditEventListRequestValidator.MaxRangeDays)
            from = to.AddDays(-AuditEventListRequestValidator.MaxRangeDays);
        var search = string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim();
        var filter = new AuditFilter(from, to, request.Category is { } c ? AuditMappings.ParseCategory(c) : null, request.ClusterId, search);

        var size = request.PageSize ?? AuditEventListRequestValidator.DefaultPageSize;
        // One more than the page tells whether an older page exists.
        var rows = await events.ListAsync(workspaceId, filter, cursor, size + 1, ct);
        var page = rows.Take(size).ToList();
        var clusterNames = (await clusters.ListAsync(workspaceId, ct)).ToDictionary(x => x.Id, x => x.Name);
        return new AuditEventPageResponse([.. page.Select(e => e.ToResponse(clusterNames))], rows.Count > size ? page[^1].ToCursor() : null);
    }
}
