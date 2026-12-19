using TimeOps.Domains.Entities;
using Xunit;

namespace TimeOps.UnitTests.Features.Credentials;

/// <summary>The invariants <see cref="Credential"/> keeps by itself, behind the validators.</summary>
public sealed class CredentialGuardTests
{
    private const string Ciphertext = "dp1:secret";

    private static readonly DateTime Now = new(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);

    private static Credential New(CredentialType type = CredentialType.Token, string? name = "git", string? algorithm = null, string? fingerprint = null,
        Guid? workspace = null) =>
        new(workspace ?? Guid.NewGuid(), name, type, Ciphertext, algorithm, fingerprint, Now);

    private static string Over(int max) => new('x', max + 1);

    [Fact]
    public void New_WithoutWorkspace_OrWithALongName_Throws()
    {
        Assert.Throws<ArgumentException>(() => New(workspace: Guid.Empty));
        Assert.Throws<ArgumentOutOfRangeException>(() => New(name: Over(Credential.NameMaxLength)));
    }

    [Fact]
    public void SshKey_NeedsAlgorithmAndFingerprint_WithinTheirColumns()
    {
        const CredentialType ssh = CredentialType.SshKey;

        Assert.Throws<ArgumentException>(() => New(ssh, algorithm: null, fingerprint: "SHA256:x"));
        Assert.Throws<ArgumentException>(() => New(ssh, algorithm: "ed25519", fingerprint: null));
        Assert.Throws<ArgumentOutOfRangeException>(() => New(ssh, algorithm: Over(Credential.KeyAlgorithmMaxLength), fingerprint: "SHA256:x"));
        Assert.Throws<ArgumentOutOfRangeException>(() => New(ssh, algorithm: "ed25519", fingerprint: Over(Credential.KeyFingerprintMaxLength)));
    }

    [Fact]
    public void Token_DropsAKeyAlgorithm()
    {
        var token = New(algorithm: "ed25519", fingerprint: "SHA256:x");

        Assert.Null(token.KeyAlgorithm);
        Assert.Null(token.KeyFingerprint);
    }

    [Fact]
    public void UpdateDetails_TooLong_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => New().UpdateDetails(Over(Credential.DescriptionMaxLength), null, Now));
        Assert.Throws<ArgumentOutOfRangeException>(() => New().UpdateDetails(null, Over(Credential.UsernameMaxLength), Now));
    }

    [Fact]
    public void UpdateDetails_WorkspaceKey_IsReadOnly()
    {
        var key = Credential.WorkspaceKey(Guid.NewGuid(), Ciphertext, "ed25519", "SHA256:x", "ssh-ed25519 AAAA timeops", Now);

        Assert.Throws<InvalidOperationException>(() => key.UpdateDetails("mine", null, Now));
    }
}
