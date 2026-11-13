using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

public sealed class SourceRepositoryConfiguration : IEntityTypeConfiguration<SourceRepository>
{
    public const string TableName = "source_repositories";
    /// <summary>Fixed name: the convention renames it once applications reference the key.</summary>
    public const string AlternateKeyName = "ak_source_repositories_workspace_id_id";
    private const string LegacyAuthTypeColumn = "auth_type";
    private const string LegacyUsernameColumn = "username";
    private const string LegacyTokenColumn = "token_ciphertext";

    public void Configure(EntityTypeBuilder<SourceRepository> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        // Composite FK target for later references (applications → repository).
        builder.HasAlternateKey(r => new { r.WorkspaceId, r.Id }).HasName(AlternateKeyName);

        builder.Property(r => r.Name).HasMaxLength(SourceRepository.NameMaxLength);
        builder.Property(r => r.Url).HasMaxLength(SourceRepository.UrlMaxLength);
        builder.Property(r => r.NormalizedUrl).HasMaxLength(SourceRepository.UrlMaxLength);
        builder.Property(r => r.Description).HasMaxLength(SourceRepository.DescriptionMaxLength);
        // Legacy columns (before the credential library), kept for the one-time move.
        builder.Property(r => r.LegacyAuthType).HasColumnName(LegacyAuthTypeColumn).HasSnakeCaseConversion();
        builder.Property(r => r.LegacyUsername).HasColumnName(LegacyUsernameColumn).HasMaxLength(SourceRepository.UsernameMaxLength);
        builder.Property(r => r.LegacyTokenCiphertext).HasColumnName(LegacyTokenColumn).HasMaxLength(SourceRepository.TokenCiphertextMaxLength);
        builder.Property(r => r.LastTestMessage).HasMaxLength(SourceRepository.TestMessageMaxLength);
        builder.Property(r => r.LastTestSha).HasMaxLength(SourceRepository.ShaMaxLength);

        builder.HasOne<Workspace>().WithMany().HasForeignKey(r => r.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        // The credential it logs in with. A credential in use cannot be deleted: the service answers 409 (CREDENTIAL_IN_USE);
        // the key cascades (as every key inside a workspace) only so that deleting a workspace works on Postgres.
        builder.HasOne<Credential>().WithMany()
            .HasForeignKey(r => new { r.WorkspaceId, r.CredentialId })
            .HasPrincipalKey(c => new { c.WorkspaceId, c.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(r => new { r.WorkspaceId, r.CredentialId });

        // One repository per name (also the list order) and per normalized URL in a workspace.
        builder.HasIndex(r => new { r.WorkspaceId, r.Name }).IsUnique();
        builder.HasIndex(r => new { r.WorkspaceId, r.NormalizedUrl }).IsUnique();
    }
}
