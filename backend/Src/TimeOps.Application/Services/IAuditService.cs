using TimeOps.Domains.Entities;

namespace TimeOps.Application.Services;

/// <summary>
/// One audited action. <see cref="Details"/> is serialized to a small JSON object: put names in it (keys, replicas),
/// <b>never secret values</b>.
/// </summary>
public sealed record AuditEntry(
    Guid? WorkspaceId,
    AuditCategory Category,
    string Action,
    AuditOutcome Outcome,
    string TargetType,
    string TargetKey,
    string TargetName,
    Guid? ClusterId = null,
    IReadOnlyDictionary<string, object?>? Details = null);

/// <summary>
/// Records audit events for any feature. The actor and trace id come from <c>ICurrentActor</c>. The event is saved at
/// once (its own save): call it after the caller's own changes were saved. A failure to record is logged and never
/// thrown, because the audited action already happened.
/// </summary>
public interface IAuditService
{
    Task RecordAsync(AuditEntry entry, CancellationToken ct);
}
