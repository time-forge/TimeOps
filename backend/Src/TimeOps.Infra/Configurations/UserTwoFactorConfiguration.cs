using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

/// <summary>Authenticator key per user (installation-level). Every query is by the primary key.</summary>
public sealed class UserTwoFactorConfiguration : IEntityTypeConfiguration<UserTwoFactor>
{
    public const string TableName = "user_two_factor";

    /// <summary>Named like the Identity tables' keys (<c>IdentityTables.ApplyNaming</c>), not after the CLR default.</summary>
    public const string UserForeignKeyName = "fk_user_two_factor_users_user_id";

    public void Configure(EntityTypeBuilder<UserTwoFactor> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(t => t.UserId);
        builder.Property(t => t.UserId).ValueGeneratedNever();
        builder.Property(t => t.KeyCiphertext).HasMaxLength(UserTwoFactor.KeyCiphertextMaxLength);
        builder.Property(t => t.PendingKeyCiphertext).HasMaxLength(UserTwoFactor.KeyCiphertextMaxLength);

        builder.HasOne<User>().WithOne().HasForeignKey<UserTwoFactor>(t => t.UserId).HasConstraintName(UserForeignKeyName)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>Recovery codes; the primary key starts with the user, so it serves every query and the foreign key.</summary>
public sealed class UserRecoveryCodeConfiguration : IEntityTypeConfiguration<UserRecoveryCode>
{
    public const string TableName = "user_recovery_codes";
    public const string UserForeignKeyName = "fk_user_recovery_codes_users_user_id";

    public void Configure(EntityTypeBuilder<UserRecoveryCode> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(c => new { c.UserId, c.CodeHash });
        builder.Property(c => c.CodeHash).HasMaxLength(UserRecoveryCode.CodeHashLength);

        builder.HasOne<User>().WithMany().HasForeignKey(c => c.UserId).HasConstraintName(UserForeignKeyName)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
