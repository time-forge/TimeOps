using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

public sealed class ServerMetricSampleConfiguration : IEntityTypeConfiguration<ServerMetricSample>
{
    public const string TableName = "server_metric_samples";

    public void Configure(EntityTypeBuilder<ServerMetricSample> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();

        builder.HasOne<Server>().WithMany()
            .HasForeignKey(s => new { s.WorkspaceId, s.ServerId })
            .HasPrincipalKey(s => new { s.WorkspaceId, s.Id })
            .OnDelete(DeleteBehavior.Cascade);

        // History of one server (detail charts); also the FK index.
        builder.HasIndex(s => new { s.WorkspaceId, s.ServerId, s.SampledAt });
        // Retention: delete everything older than the window.
        builder.HasIndex(s => s.SampledAt);
    }
}
