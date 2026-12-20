using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

public sealed class VariableGroupConfiguration : IEntityTypeConfiguration<VariableGroup>
{
    public const string TableName = "variable_groups";

    public void Configure(EntityTypeBuilder<VariableGroup> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(g => g.Id);
        builder.Property(g => g.Id).ValueGeneratedNever();
        builder.HasAlternateKey(g => new { g.WorkspaceId, g.Id });
        builder.Ignore(g => g.IsDefault);

        builder.Property(g => g.Name).HasMaxLength(VariableGroup.NameMaxLength);
        builder.Property(g => g.Description).HasMaxLength(VariableGroup.DescriptionMaxLength);
        builder.Property(g => g.Provider).HasSnakeCaseConversion();

        builder.HasOne<Workspace>().WithMany().HasForeignKey(g => g.WorkspaceId).OnDelete(DeleteBehavior.Cascade);

        // Scopes belong to the group, always loaded with it.
        builder.HasMany(g => g.Scopes).WithOne()
            .HasForeignKey(s => new { s.WorkspaceId, s.GroupId })
            .HasPrincipalKey(g => new { g.WorkspaceId, g.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(g => g.Scopes).UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();

        // One group per name in a workspace; also the list order.
        builder.HasIndex(g => new { g.WorkspaceId, g.Name }).IsUnique();
    }
}

public sealed class VariableGroupScopeConfiguration : IEntityTypeConfiguration<VariableGroupScope>
{
    public const string TableName = "variable_group_scopes";

    public void Configure(EntityTypeBuilder<VariableGroupScope> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.NamespacePattern).HasMaxLength(VariableGroupScope.NamespacePatternMaxLength);

        // ClusterService refuses to delete a cluster a scope names (CLUSTER_USED_BY_VARIABLE_GROUP): removing the scope
        // would turn a restricted group into one usable anywhere. The database cascades only so that deleting a
        // workspace (which removes its groups too) works on Postgres, where NO ACTION is checked before the scopes'
        // own cascade from the group has run.
        builder.HasOne<Cluster>().WithMany()
            .HasForeignKey(s => new { s.WorkspaceId, s.ClusterId })
            .HasPrincipalKey(c => new { c.WorkspaceId, c.Id })
            .OnDelete(DeleteBehavior.Cascade);

        // Same for environments: EnvironmentService refuses to delete one a scope names (ENVIRONMENT_IN_USE).
        builder.HasOne<AppEnvironment>().WithMany()
            .HasForeignKey(s => new { s.WorkspaceId, s.EnvironmentId })
            .HasPrincipalKey(e => new { e.WorkspaceId, e.Id })
            .OnDelete(DeleteBehavior.Cascade);

        // The group's scopes (FK), "is this cluster / environment named by a scope" (FKs).
        builder.HasIndex(s => new { s.WorkspaceId, s.GroupId });
        builder.HasIndex(s => new { s.WorkspaceId, s.ClusterId });
        builder.HasIndex(s => new { s.WorkspaceId, s.EnvironmentId });
    }
}
