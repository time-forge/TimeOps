using TimeOps.Provisioning.Ssh;
using Xunit;

namespace TimeOps.Provisioning.Tests;

public sealed class SshKeyGeneratorTests
{
    private const string Comment = "timeops@workspace";

    [Fact]
    public void Ed25519_PrivateKeyIsReadableAndMatchesThePublicLine()
    {
        var key = SshKeyGenerator.GenerateEd25519(Comment);

        Assert.StartsWith("-----BEGIN OPENSSH PRIVATE KEY-----", key.PrivateKey, StringComparison.Ordinal);
        Assert.StartsWith("ssh-ed25519 ", key.PublicKey, StringComparison.Ordinal);
        Assert.EndsWith(" " + Comment, key.PublicKey, StringComparison.Ordinal);

        var inspected = SshKeyInspector.Inspect(key.PrivateKey, passphrase: null);
        Assert.Equal(SshKeyInspector.Ed25519, inspected.Algorithm);
        Assert.Equal(key.Fingerprint, inspected.Fingerprint);
        var blob = Convert.FromBase64String(key.PublicKey.Split(' ')[1]);
        Assert.Equal(key.Fingerprint, SshKeyInspector.Fingerprint(blob));
    }

    [Fact]
    public void Ed25519_EveryKeyIsNew() =>
        Assert.NotEqual(SshKeyGenerator.GenerateEd25519(Comment).Fingerprint, SshKeyGenerator.GenerateEd25519(Comment).Fingerprint);
}
