using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

/// <summary>
/// <c>settings</c> (spec 2026-12-08-settings-table-design): installation rows (no workspace) and workspace rows in one
/// table. NULLs never collide in a unique index on either provider, so each scope has its own partial unique index.
/// </summary>
public sealed class SettingConfiguration : IEntityTypeConfiguration<Setting>
{
    public const string TableName = "settings";
    public const string InstallationKeyIndex = "ux_settings_installation_key";
    public const string WorkspaceKeyIndex = "ux_settings_workspace_key";
    /// <summary>Portable SQL (SQLite and Postgres).</summary>
    private const string InstallationFilter = "workspace_id IS NULL";
    private const string WorkspaceFilter = "workspace_id IS NOT NULL";

    public void Configure(EntityTypeBuilder<Setting> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Key).HasMaxLength(Setting.KeyMaxLength);
        builder.Property(s => s.Value).HasMaxLength(Setting.ValueMaxLength);
        builder.Property(s => s.ChangeToken).IsConcurrencyToken();

        builder.HasOne<Workspace>().WithMany().HasForeignKey(s => s.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        // A section once installation-wide, and once per workspace; each serves FindAsync of its scope (the second also the FK).
        builder.HasIndex(s => s.Key).IsUnique().HasFilter(InstallationFilter).HasDatabaseName(InstallationKeyIndex);
        builder.HasIndex(s => new { s.WorkspaceId, s.Key }).IsUnique().HasFilter(WorkspaceFilter).HasDatabaseName(WorkspaceKeyIndex);
    }
}
