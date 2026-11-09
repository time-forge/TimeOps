using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TimeOps.Infra.Configurations;

/// <summary>Framework entity; only renamed and bounded (no unbounded columns, docs/database.md).</summary>
public sealed class DataProtectionKeyConfiguration : IEntityTypeConfiguration<DataProtectionKey>
{
    public const string TableName = "data_protection_keys";
    public const int FriendlyNameMaxLength = 200;
    public const int XmlMaxLength = 16000;

    public void Configure(EntityTypeBuilder<DataProtectionKey> builder)
    {
        builder.ToTable(TableName);
        builder.Property(k => k.FriendlyName).HasMaxLength(FriendlyNameMaxLength);
        builder.Property(k => k.Xml).HasMaxLength(XmlMaxLength);
    }
}
