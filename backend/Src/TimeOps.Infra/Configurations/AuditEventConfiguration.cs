using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

/// <summary>
/// Append-only audit trail. No foreign keys (history outlives deleted workspaces, clusters, users). Every index ends in
/// <c>occurred_at</c>: queries always have a time range and read newest first with a limit, so a scan stops early.
/// </summary>
public sealed class AuditEventConfiguration : IEntityTypeConfiguration<AuditEvent>
{
    public const string TableName = "audit_events";
    public const string FailuresIndex = "ix_audit_events_failures";
    private const string FailuresFilter = "outcome <> 'succeeded'";

    public void Configure(EntityTypeBuilder<AuditEvent> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();

        builder.Property(e => e.Category).HasSnakeCaseConversion();
        builder.Property(e => e.Action).HasMaxLength(AuditEvent.ActionMaxLength);
        builder.Property(e => e.Outcome).HasSnakeCaseConversion();
        builder.Property(e => e.ActorName).HasMaxLength(AuditEvent.ActorNameMaxLength);
        builder.Property(e => e.TargetType).HasMaxLength(AuditEvent.TargetTypeMaxLength);
        builder.Property(e => e.TargetKey).HasMaxLength(AuditEvent.TargetKeyMaxLength);
        builder.Property(e => e.TargetName).HasMaxLength(AuditEvent.TargetNameMaxLength);
        builder.Property(e => e.Details).HasMaxLength(AuditEvent.DetailsMaxLength);
        builder.Property(e => e.TraceId).HasMaxLength(AuditEvent.TraceIdMaxLength);

        // Workspace feed, newest first; id breaks ties for the keyset cursor.
        builder.HasIndex(e => new { e.WorkspaceId, e.OccurredAt, e.Id });
        // Filter by category.
        builder.HasIndex(e => new { e.WorkspaceId, e.Category, e.OccurredAt });
        // Filter by actor (within the workspace).
        builder.HasIndex(e => new { e.WorkspaceId, e.ActorUserId, e.OccurredAt });
        // Filter by cluster.
        builder.HasIndex(e => new { e.WorkspaceId, e.ClusterId, e.OccurredAt });
        // History of one object.
        builder.HasIndex(e => new { e.WorkspaceId, e.TargetType, e.TargetKey, e.OccurredAt });
        // "Failed / denied only": few rows, so a filtered index.
        builder.HasIndex(e => new { e.WorkspaceId, e.OccurredAt }).HasFilter(FailuresFilter).HasDatabaseName(FailuresIndex);
        // Retention (all workspaces) and the system-wide view.
        builder.HasIndex(e => e.OccurredAt);
    }
}
