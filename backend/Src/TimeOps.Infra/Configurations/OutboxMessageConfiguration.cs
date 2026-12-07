using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

/// <summary><c>outbox_messages</c> (docs/outbox.md). <c>aggregate_id</c> has no foreign key (the type names its table); the workspace cascades.</summary>
public sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public const string TableName = "outbox_messages";

    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.Type).HasMaxLength(OutboxMessage.TypeMaxLength);
        builder.Property(m => m.Status).HasSnakeCaseConversion();
        builder.Property(m => m.LockedBy).HasMaxLength(OutboxMessage.LockedByMaxLength);
        builder.Property(m => m.Error).HasMaxLength(OutboxMessage.ErrorMaxLength);

        builder.HasOne<Workspace>().WithMany().HasForeignKey(m => m.WorkspaceId).OnDelete(DeleteBehavior.Cascade);

        // The worker: due pending messages, expired leases, processed cleanup.
        builder.HasIndex(m => new { m.Status, m.NextAttemptAt });
        // One group: claim, live-claim check, "already open" check.
        builder.HasIndex(m => new { m.Type, m.AggregateId, m.Status });
        // Claimed by a token: renew, complete, release.
        builder.HasIndex(m => m.LockedBy);
        builder.HasIndex(m => m.WorkspaceId);
    }
}
