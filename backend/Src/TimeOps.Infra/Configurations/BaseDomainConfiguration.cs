using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

/// <summary>
/// <c>base_domains</c> (spec 2026-12-07-base-domains-design): one table for every runtime, exactly one target (Docker
/// host now, cluster later), each a composite FK that cascades with its target.
/// </summary>
public sealed class BaseDomainConfiguration : IEntityTypeConfiguration<BaseDomain>
{
    public const string TableName = "base_domains";
    public const string OneTargetConstraint = "ck_base_domains_one_target";
    /// <summary>Portable SQL (SQLite and Postgres): exactly one of the target columns is set.</summary>
    private const string OneTargetSql = "(docker_host_id IS NULL) <> (cluster_id IS NULL)";

    public void Configure(EntityTypeBuilder<BaseDomain> builder)
    {
        builder.ToTable(TableName, t => t.HasCheckConstraint(OneTargetConstraint, OneTargetSql));
        builder.HasKey(b => b.Id);
        builder.Property(b => b.Id).ValueGeneratedNever();
        builder.Property(b => b.Name).HasMaxLength(BaseDomain.NameMaxLength);
        builder.Property(b => b.DnsStatus).HasSnakeCaseConversion();
        builder.Property(b => b.DnsAddressesJson).HasMaxLength(DockerAppDomain.DnsAddressesMaxLength);

        builder.HasOne<DockerHost>().WithMany()
            .HasForeignKey(b => new { b.WorkspaceId, b.DockerHostId })
            .HasPrincipalKey(h => new { h.WorkspaceId, h.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Cluster>().WithMany()
            .HasForeignKey(b => new { b.WorkspaceId, b.ClusterId })
            .HasPrincipalKey(c => new { c.WorkspaceId, c.Id })
            .OnDelete(DeleteBehavior.Cascade);

        // A name once per target; serve the list by target, the Docker host FK and "name taken".
        builder.HasIndex(b => new { b.WorkspaceId, b.DockerHostId, b.Name }).IsUnique();
        builder.HasIndex(b => new { b.WorkspaceId, b.ClusterId, b.Name }).IsUnique();
    }
}
