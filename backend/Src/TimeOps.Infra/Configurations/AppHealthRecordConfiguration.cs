using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

/// <summary>
/// <c>app_health</c>: the last check per application, any kind. <c>app_id</c> has no foreign key (it points into the table
/// <c>kind</c> names); the workspace cascades.
/// </summary>
public sealed class AppHealthRecordConfiguration : IEntityTypeConfiguration<AppHealthRecord>
{
    public const string TableName = "app_health";

    public void Configure(EntityTypeBuilder<AppHealthRecord> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(h => h.Id);
        builder.Property(h => h.Id).ValueGeneratedNever();
        builder.Property(h => h.Kind).HasSnakeCaseConversion();
        builder.Property(h => h.State).HasSnakeCaseConversion();
        builder.Property(h => h.Reason).HasSnakeCaseConversion();
        builder.Property(h => h.Message).HasMaxLength(AppHealthRecord.MessageMaxLength);
        builder.Property(h => h.MetadataJson).HasMaxLength(AppHealthRecord.MetadataJsonMaxLength);

        builder.HasOne<Workspace>().WithMany().HasForeignKey(h => h.WorkspaceId).OnDelete(DeleteBehavior.Cascade);

        // One row per application; serves find, list by kind / ids, and the workspace FK.
        builder.HasIndex(h => new { h.WorkspaceId, h.Kind, h.AppId }).IsUnique();
        // Applications in a state (degraded ones, later alerts).
        builder.HasIndex(h => new { h.WorkspaceId, h.Kind, h.State });
    }
}
