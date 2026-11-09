using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TimeOps.Infra.Configurations;

/// <summary>Table names of the Identity schema (the snake_case convention alone would give "asp_net_users").</summary>
public static class IdentityTables
{
    public const string Users = "users";
    public const string Roles = "roles";
    public const string UserRoles = "user_roles";
    public const string UserClaims = "user_claims";
    public const string UserLogins = "user_logins";
    public const string UserTokens = "user_tokens";
    public const string RoleClaims = "role_claims";

    /// <summary>Claim types/values, login providers and keys, token names.</summary>
    public const int KeyMaxLength = 256;

    public const int TokenValueMaxLength = 512;

    private static readonly HashSet<string> All = [Users, Roles, UserRoles, UserClaims, UserLogins, UserTokens, RoleClaims];

    /// <summary>
    /// Names keys, foreign keys and indexes of the Identity tables like the rest of the schema
    /// (<c>pk_users</c>, <c>fk_user_roles_users_user_id</c>, <c>ix_users_normalized_email</c>). Identity hard-codes
    /// some index names ("EmailIndex") and the snake_case convention names constraints before the tables are renamed
    /// ("asp_net_users"). Called after all configurations, when every table has its final name.
    /// </summary>
    public static void ApplyNaming(ModelBuilder modelBuilder)
    {
        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            var table = entity.GetTableName();
            if (table is null || !All.Contains(table)) continue;

            entity.FindPrimaryKey()?.SetName($"pk_{table}");

            foreach (var foreignKey in entity.GetForeignKeys())
                foreignKey.SetConstraintName(
                    $"fk_{table}_{foreignKey.PrincipalEntityType.GetTableName()}_{Columns(foreignKey.Properties)}");

            foreach (var index in entity.GetIndexes())
                index.SetDatabaseName($"ix_{table}_{Columns(index.Properties)}");
        }
    }

    private static string Columns(IEnumerable<IMutableProperty> properties) =>
        string.Join('_', properties.Select(p => p.GetColumnName()));
}

/// <summary>Identity's child tables: renamed and bounded (no unbounded columns). Not used by TimeOps yet.</summary>
public sealed class IdentityTablesConfiguration :
    IEntityTypeConfiguration<IdentityUserRole<Guid>>,
    IEntityTypeConfiguration<IdentityUserClaim<Guid>>,
    IEntityTypeConfiguration<IdentityUserLogin<Guid>>,
    IEntityTypeConfiguration<IdentityUserToken<Guid>>,
    IEntityTypeConfiguration<IdentityRoleClaim<Guid>>
{
    public void Configure(EntityTypeBuilder<IdentityUserRole<Guid>> builder) =>
        builder.ToTable(IdentityTables.UserRoles);

    public void Configure(EntityTypeBuilder<IdentityUserClaim<Guid>> builder)
    {
        builder.ToTable(IdentityTables.UserClaims);
        builder.Property(c => c.ClaimType).HasMaxLength(IdentityTables.KeyMaxLength);
        builder.Property(c => c.ClaimValue).HasMaxLength(IdentityTables.KeyMaxLength);
    }

    public void Configure(EntityTypeBuilder<IdentityUserLogin<Guid>> builder)
    {
        builder.ToTable(IdentityTables.UserLogins);
        builder.Property(l => l.LoginProvider).HasMaxLength(IdentityTables.KeyMaxLength);
        builder.Property(l => l.ProviderKey).HasMaxLength(IdentityTables.KeyMaxLength);
        builder.Property(l => l.ProviderDisplayName).HasMaxLength(IdentityTables.KeyMaxLength);
    }

    public void Configure(EntityTypeBuilder<IdentityUserToken<Guid>> builder)
    {
        builder.ToTable(IdentityTables.UserTokens);
        builder.Property(t => t.LoginProvider).HasMaxLength(IdentityTables.KeyMaxLength);
        builder.Property(t => t.Name).HasMaxLength(IdentityTables.KeyMaxLength);
        builder.Property(t => t.Value).HasMaxLength(IdentityTables.TokenValueMaxLength);
    }

    public void Configure(EntityTypeBuilder<IdentityRoleClaim<Guid>> builder)
    {
        builder.ToTable(IdentityTables.RoleClaims);
        builder.Property(c => c.ClaimType).HasMaxLength(IdentityTables.KeyMaxLength);
        builder.Property(c => c.ClaimValue).HasMaxLength(IdentityTables.KeyMaxLength);
    }
}
