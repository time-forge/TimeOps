using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

/// <summary>
/// <c>security_rules</c> (spec 2026-12-17-security-rules-design), installation-wide. No index for reads: all rules (at most
/// 50 of each kind and the system rules) are always read together.
/// </summary>
public sealed class SecurityRuleConfiguration : IEntityTypeConfiguration<SecurityRule>
{
    public const string TableName = "security_rules";
    /// <summary>Portable SQL (SQLite and Postgres).</summary>
    private const string SystemFilter = "system_key IS NOT NULL";

    public void Configure(EntityTypeBuilder<SecurityRule> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Name).HasMaxLength(SecurityRule.NameMaxLength);
        builder.Property(r => r.NormalizedName).HasMaxLength(SecurityRule.NameMaxLength);
        builder.Property(r => r.SystemKey).HasMaxLength(SecurityRule.SystemKeyMaxLength);
        builder.Property(r => r.Kind).HasSnakeCaseConversion();
        builder.Property(r => r.Action).HasSnakeCaseConversion();
        builder.Property(r => r.Conditions).HasMaxLength(SecurityRule.ConditionsMaxLength);
        builder.Property(r => r.ChangeToken).IsConcurrencyToken();

        builder.HasIndex(r => r.NormalizedName).IsUnique();
        builder.HasIndex(r => r.SystemKey).IsUnique().HasFilter(SystemFilter);
    }
}
