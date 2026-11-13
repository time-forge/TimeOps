using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

public sealed class CredentialConfiguration : IEntityTypeConfiguration<Credential>
{
    public const string TableName = "credentials";
    public const string WorkspaceKeyIndex = "ux_credentials_workspace_key";
    private const string WorkspaceKeyFilter = "source = 'generated'";

    public void Configure(EntityTypeBuilder<Credential> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        // Composite FK target: servers reference (workspace_id, credential_id).
        builder.HasAlternateKey(c => new { c.WorkspaceId, c.Id });

        builder.Property(c => c.Name).HasMaxLength(Credential.NameMaxLength);
        builder.Property(c => c.Type).HasSnakeCaseConversion();
        builder.Property(c => c.Source).HasSnakeCaseConversion();
        builder.Property(c => c.PublicKey).HasMaxLength(Credential.PublicKeyMaxLength);
        builder.Property(c => c.SecretCiphertext).HasMaxLength(Credential.SecretCiphertextMaxLength);
        builder.Property(c => c.KeyAlgorithm).HasMaxLength(Credential.KeyAlgorithmMaxLength);
        builder.Property(c => c.KeyFingerprint).HasMaxLength(Credential.KeyFingerprintMaxLength);
        builder.Property(c => c.Description).HasMaxLength(Credential.DescriptionMaxLength);
        builder.Property(c => c.Username).HasMaxLength(Credential.UsernameMaxLength);

        builder.HasOne<Workspace>().WithMany().HasForeignKey(c => c.WorkspaceId).OnDelete(DeleteBehavior.Cascade);

        // Name uniqueness per workspace (NULL = private credentials, never equal to each other on both providers).
        builder.HasIndex(c => new { c.WorkspaceId, c.Name }).IsUnique();
        // At most one generated key per workspace; also the lookup of "the TimeOps key". Same SQL on both providers.
        builder.HasIndex(c => c.WorkspaceId).IsUnique().HasFilter(WorkspaceKeyFilter).HasDatabaseName(WorkspaceKeyIndex);
    }
}
