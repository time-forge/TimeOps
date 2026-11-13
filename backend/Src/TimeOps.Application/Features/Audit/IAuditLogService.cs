using FluentResults;
using TimeOps.Contracts.Audit;

namespace TimeOps.Application.Features.Audit;

/// <summary>Reads the workspace's audit trail (the Audit log page). Reading it is not audited.</summary>
public interface IAuditLogService
{
    Task<Result<AuditEventPageResponse>> ListAsync(Guid workspaceId, AuditEventListRequest request, CancellationToken ct);
}
