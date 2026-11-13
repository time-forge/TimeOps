using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

public sealed class SourceRepositoryConfiguration : IEntityTypeConfiguration<SourceRepository>
{
    public const string TableName = "source_repositories";
    /// <summary>Fixed name: the convention renames it once applications reference the key.</summary>
    public const string AlternateKeyName = "ak_source_repositories_workspace_id_id";

    public void Configure(EntityTypeBuilder<SourceRepository> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        // Composite FK target for later references (applications → repository).
        builder.HasAlternateKey(r => new { r.WorkspaceId, r.Id }).HasName(AlternateKeyName);
        builder.Ignore(r => r.HasToken);

        builder.Property(r => r.Name).HasMaxLength(SourceRepository.NameMaxLength);
        builder.Property(r => r.Url).HasMaxLength(SourceRepository.UrlMaxLength);
        builder.Property(r => r.NormalizedUrl).HasMaxLength(SourceRepository.UrlMaxLength);
        builder.Property(r => r.Description).HasMaxLength(SourceRepository.DescriptionMaxLength);
        builder.Property(r => r.AuthType).HasSnakeCaseConversion();
        builder.Property(r => r.Username).HasMaxLength(SourceRepository.UsernameMaxLength);
        builder.Property(r => r.TokenCiphertext).HasMaxLength(SourceRepository.TokenCiphertextMaxLength);
        builder.Property(r => r.LastTestMessage).HasMaxLength(SourceRepository.TestMessageMaxLength);
        builder.Property(r => r.LastTestSha).HasMaxLength(SourceRepository.ShaMaxLength);

        builder.HasOne<Workspace>().WithMany().HasForeignKey(r => r.WorkspaceId).OnDelete(DeleteBehavior.Cascade);

        // One repository per name (also the list order) and per normalized URL in a workspace.
        builder.HasIndex(r => new { r.WorkspaceId, r.Name }).IsUnique();
        builder.HasIndex(r => new { r.WorkspaceId, r.NormalizedUrl }).IsUnique();
    }
}
