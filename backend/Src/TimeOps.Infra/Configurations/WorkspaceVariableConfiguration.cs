using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

/// <summary><c>workspace_variables</c>: the same shape and rules as <see cref="WorkspaceSecretConfiguration"/>, with a plain value.</summary>
public sealed class WorkspaceVariableConfiguration : IEntityTypeConfiguration<WorkspaceVariable>
{
    public const string TableName = "workspace_variables";

    public void Configure(EntityTypeBuilder<WorkspaceVariable> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(v => v.Id);
        builder.Property(v => v.Id).ValueGeneratedNever();
        builder.HasAlternateKey(v => new { v.WorkspaceId, v.Id });

        builder.Property(v => v.Name).HasMaxLength(WorkspaceVariable.NameMaxLength);
        builder.Property(v => v.Description).HasMaxLength(WorkspaceVariable.DescriptionMaxLength);
        builder.Property(v => v.Value).HasMaxLength(WorkspaceVariable.ValueMaxBytes);

        builder.HasOne<Workspace>().WithMany().HasForeignKey(v => v.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        // Cascade for workspace deletion only: VariableGroupService refuses to delete a group holding variables.
        builder.HasOne<VariableGroup>().WithMany()
            .HasForeignKey(v => new { v.WorkspaceId, v.GroupId })
            .HasPrincipalKey(g => new { g.WorkspaceId, g.Id })
            .OnDelete(DeleteBehavior.Cascade);

        // One variable per name in a group; also the group FK and the lookup of names in attached groups.
        builder.HasIndex(v => new { v.WorkspaceId, v.GroupId, v.Name }).IsUnique();
        // The list order (by name across groups).
        builder.HasIndex(v => new { v.WorkspaceId, v.Name });
    }
}
