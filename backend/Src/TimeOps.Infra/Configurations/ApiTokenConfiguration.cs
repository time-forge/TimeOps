using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

/// <summary>Personal access tokens (installation-level: owned by a user, no workspace id).</summary>
public sealed class ApiTokenConfiguration : IEntityTypeConfiguration<ApiToken>
{
    public const string TableName = "api_tokens";
    public const string ScopesField = "_scopes";
    public const string ScopesColumn = "scopes";

    /// <summary>Named like the Identity tables' keys (<c>IdentityTables.ApplyNaming</c>), not after the CLR default.</summary>
    public const string UserForeignKeyName = "fk_api_tokens_users_user_id";

    public void Configure(EntityTypeBuilder<ApiToken> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();

        builder.Property(t => t.Name).HasMaxLength(ApiToken.NameMaxLength);
        builder.Property(t => t.TokenHash).HasMaxLength(ApiToken.TokenHashLength);
        builder.Property(t => t.DisplayPrefix).HasMaxLength(ApiToken.DisplayPrefixLength);
        builder.Property<string>(ScopesField).HasColumnName(ScopesColumn).HasMaxLength(ApiToken.ScopesMaxLength);
        builder.Ignore(t => t.Scopes);

        builder.HasOne<User>().WithMany().HasForeignKey(t => t.UserId).HasConstraintName(UserForeignKeyName)
            .OnDelete(DeleteBehavior.Cascade);

        // Selected workspaces belong to the token, always loaded with it.
        builder.HasMany(t => t.Workspaces).WithOne().HasForeignKey(w => w.TokenId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(t => t.Workspaces).UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();

        // Authentication: one lookup per MCP request.
        builder.HasIndex(t => t.TokenHash).IsUnique();
        // FK; the user's list, active count and name check. ListAllAsync (system admin) scans: few rows.
        builder.HasIndex(t => new { t.UserId, t.Name });
    }
}

public sealed class ApiTokenWorkspaceConfiguration : IEntityTypeConfiguration<ApiTokenWorkspace>
{
    public const string TableName = "api_token_workspaces";

    public void Configure(EntityTypeBuilder<ApiTokenWorkspace> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(w => new { w.TokenId, w.WorkspaceId });

        // Deleting a workspace removes the link only: the token keeps its other workspaces and never becomes "all".
        builder.HasOne<Workspace>().WithMany().HasForeignKey(w => w.WorkspaceId).OnDelete(DeleteBehavior.Cascade);

        // FK (Postgres creates no index for it): the workspace delete cascade.
        builder.HasIndex(w => w.WorkspaceId);
    }
}
