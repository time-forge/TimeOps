using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

public sealed class EnvironmentConfiguration : IEntityTypeConfiguration<AppEnvironment>
{
    public const string TableName = "environments";

    public void Configure(EntityTypeBuilder<AppEnvironment> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        // Composite FK target: rules and variable group scopes reference (workspace_id, environment_id).
        builder.HasAlternateKey(e => new { e.WorkspaceId, e.Id });

        builder.Property(e => e.Name).HasMaxLength(AppEnvironment.NameMaxLength);
        builder.Property(e => e.NormalizedName).HasMaxLength(AppEnvironment.NameMaxLength);
        builder.Property(e => e.Description).HasMaxLength(AppEnvironment.DescriptionMaxLength);
        builder.Property(e => e.Color).HasMaxLength(AppEnvironment.ColorMaxLength);

        builder.HasOne<Workspace>().WithMany().HasForeignKey(e => e.WorkspaceId).OnDelete(DeleteBehavior.Cascade);

        // Rules belong to the environment, always loaded with it.
        builder.HasMany(e => e.Rules).WithOne()
            .HasForeignKey(r => new { r.WorkspaceId, r.EnvironmentId })
            .HasPrincipalKey(e => new { e.WorkspaceId, e.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(e => e.Rules).UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();

        // One environment per name (ignoring case and spaces) in a workspace.
        builder.HasIndex(e => new { e.WorkspaceId, e.NormalizedName }).IsUnique();
        // The list, in promotion order.
        builder.HasIndex(e => new { e.WorkspaceId, e.SortOrder });
    }
}

public sealed class EnvironmentRuleConfiguration : IEntityTypeConfiguration<EnvironmentRule>
{
    public const string TableName = "environment_rules";

    public void Configure(EntityTypeBuilder<EnvironmentRule> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.NamespacePattern).HasMaxLength(VariableGroupScope.NamespacePatternMaxLength);
        builder.Property(r => r.Mode).HasSnakeCaseConversion().HasMaxLength(EnvironmentRule.ModeMaxLength);
        // Rules older than Docker applications are cluster rules.
        builder.Property(r => r.Target).HasSnakeCaseConversion().HasMaxLength(EnvironmentRule.TargetMaxLength)
            .HasDefaultValue(EnvironmentRuleTarget.Cluster);
        builder.Ignore(r => r.Specificity);

        // Deleting a cluster removes the rules naming it (a rule only guides placement; nothing widens).
        builder.HasOne<Cluster>().WithMany()
            .HasForeignKey(r => new { r.WorkspaceId, r.ClusterId })
            .HasPrincipalKey(c => new { c.WorkspaceId, c.Id })
            .OnDelete(DeleteBehavior.Cascade);

        // Deleting a Docker host removes the rules naming it, like a cluster.
        builder.HasOne<DockerHost>().WithMany()
            .HasForeignKey(r => new { r.WorkspaceId, r.DockerHostId })
            .HasPrincipalKey(h => new { h.WorkspaceId, h.Id })
            .OnDelete(DeleteBehavior.Cascade);

        // The environment's rules (FK), the cluster FK and the Docker host FK.
        builder.HasIndex(r => new { r.WorkspaceId, r.EnvironmentId });
        builder.HasIndex(r => new { r.WorkspaceId, r.ClusterId });
        builder.HasIndex(r => new { r.WorkspaceId, r.DockerHostId });
    }
}
