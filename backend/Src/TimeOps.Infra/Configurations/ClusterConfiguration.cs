using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

public sealed class ClusterConfiguration : IEntityTypeConfiguration<Cluster>
{
    public const string TableName = "clusters";

    public void Configure(EntityTypeBuilder<Cluster> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.HasAlternateKey(c => new { c.WorkspaceId, c.Id });

        builder.Property(c => c.Name).HasMaxLength(Cluster.NameMaxLength);
        builder.Property(c => c.KubeVersion).HasMaxLength(Cluster.KubeVersionMaxLength);
        builder.Property(c => c.Status).HasSnakeCaseConversion();
        builder.Property(c => c.StatusReason).HasMaxLength(Cluster.StatusReasonMaxLength);
        builder.Property(c => c.Source).HasSnakeCaseConversion();
        builder.Property(c => c.KubeconfigCiphertext).HasMaxLength(Cluster.KubeconfigCiphertextMaxLength);
        builder.Property(c => c.ApiServer).HasMaxLength(Cluster.ApiServerMaxLength);
        builder.Property(c => c.ContextName).HasMaxLength(Cluster.ContextNameMaxLength);
        builder.Ignore(c => c.PrimaryServerId);

        builder.HasOne<Workspace>().WithMany().HasForeignKey(c => c.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(c => c.Nodes).WithOne()
            .HasForeignKey(n => new { n.WorkspaceId, n.ClusterId })
            .HasPrincipalKey(c => new { c.WorkspaceId, c.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(c => c.Nodes).HasField("_nodes").UsePropertyAccessMode(PropertyAccessMode.Field);

        // Unique name per workspace (also the clusters list by name).
        builder.HasIndex(c => new { c.WorkspaceId, c.Name }).IsUnique();
    }
}

public sealed class ClusterNodeConfiguration : IEntityTypeConfiguration<ClusterNode>
{
    public const string TableName = "cluster_nodes";

    public void Configure(EntityTypeBuilder<ClusterNode> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(n => n.Id);
        builder.Property(n => n.Id).ValueGeneratedNever();
        builder.Property(n => n.Role).HasSnakeCaseConversion();

        // A server cannot be deleted while it is a node: the service answers 409 (SERVER_IN_CLUSTER). The key cascades only
        // so that deleting a workspace works on Postgres (a RESTRICT key is checked before the node's own cascade).
        builder.HasOne<Server>().WithMany()
            .HasForeignKey(n => new { n.WorkspaceId, n.ServerId })
            .HasPrincipalKey(s => new { s.WorkspaceId, s.Id })
            .OnDelete(DeleteBehavior.Cascade);

        // A server is in at most one cluster; "is this server a node?" (server delete, run locks); server FK.
        builder.HasIndex(n => new { n.WorkspaceId, n.ServerId }).IsUnique();
        // Nodes of a cluster (FK index).
        builder.HasIndex(n => new { n.WorkspaceId, n.ClusterId });
    }
}
