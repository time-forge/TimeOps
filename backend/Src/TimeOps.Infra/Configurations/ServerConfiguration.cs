using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

public sealed class ServerConfiguration : IEntityTypeConfiguration<Server>
{
    public const string TableName = "servers";

    public void Configure(EntityTypeBuilder<Server> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.HasAlternateKey(s => new { s.WorkspaceId, s.Id });

        builder.Property(s => s.Name).HasMaxLength(Server.NameMaxLength);
        builder.Property(s => s.Host).HasMaxLength(Server.HostMaxLength);
        builder.Property(s => s.Username).HasMaxLength(Server.UsernameMaxLength);
        builder.Property(s => s.HostKeyAlgorithm).HasMaxLength(Server.HostKeyAlgorithmMaxLength);
        builder.Property(s => s.HostKeyFingerprint).HasMaxLength(Server.HostKeyFingerprintMaxLength);
        builder.Property(s => s.Status).HasSnakeCaseConversion();
        builder.Property(s => s.ConnectionVersion).IsConcurrencyToken();
        builder.Property(s => s.StatusReason).HasMaxLength(Server.StatusReasonMaxLength);
        builder.Property(s => s.Facts).HasJsonConversion(ServerFacts.JsonMaxLength).HasColumnName("facts_json");
        builder.Property(s => s.LatestMetrics).HasJsonConversion(ServerMetrics.JsonMaxLength).HasColumnName("latest_metrics_json");

        builder.HasOne<Workspace>().WithMany().HasForeignKey(s => s.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        // Same-workspace credential only; a credential in use cannot be deleted.
        builder.HasOne<Credential>().WithMany()
            .HasForeignKey(s => new { s.WorkspaceId, s.CredentialId })
            .HasPrincipalKey(c => new { c.WorkspaceId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(s => new { s.WorkspaceId, s.Name }).IsUnique();
        builder.HasIndex(s => new { s.WorkspaceId, s.CredentialId });
    }
}
