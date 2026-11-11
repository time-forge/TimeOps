using System.Text.Json;
using Microsoft.Extensions.Logging;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Services;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Audit;

public sealed class AuditService(
    IAuditEventRepository events,
    ICurrentActor actor,
    TimeProvider time,
    ILogger<AuditService> logger) : IAuditService
{
    /// <summary>Marker appended when the details JSON had to be cut to fit the column.</summary>
    private const string TruncatedDetails = "{\"truncated\":true}";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task RecordAsync(AuditEntry entry, CancellationToken ct)
    {
        try
        {
            var details = entry.Details is null || entry.Details.Count == 0 ? null : JsonSerializer.Serialize(entry.Details, Json);
            if (details is not null && details.Length > AuditEvent.DetailsMaxLength) details = TruncatedDetails;
            var audit = new AuditEvent(entry.WorkspaceId, time.GetUtcNow().UtcDateTime, entry.Category, entry.Action, entry.Outcome,
                actor.UserId, actor.Name, entry.ClusterId, entry.TargetType, entry.TargetKey, entry.TargetName, details, actor.TraceId);
            await events.AddAsync(audit, ct);
            await events.SaveChangesAsync(ct);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // The action already happened: losing its audit line must not turn it into a failure. No details logged.
            logger.LogError(error, "Could not record audit event {Action} on {TargetType} {TargetKey}", entry.Action, entry.TargetType, entry.TargetKey);
        }
    }
}
