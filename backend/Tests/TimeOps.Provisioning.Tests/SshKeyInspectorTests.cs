using TimeOps.Provisioning.Ssh;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Provisioning.Tests;

/// <summary>Fixture keys were generated with ssh-keygen for these tests; fingerprints come from `ssh-keygen -lf`.</summary>
public sealed class SshKeyInspectorTests
{
    private const string Passphrase = "s3cret-pass";

    private static string Key(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Keys", name));

    private static string Fingerprint(string name) =>
        File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Keys", "fingerprints.txt"))
            .Select(line => line.Split(' '))
            .Single(parts => parts[0] == name)[1];

    [Theory]
    [InlineData("id_ed25519", "ed25519")]
    [InlineData("id_rsa", "rsa")]
    [InlineData("id_ecdsa", "ecdsa")]
    public void Inspect_ValidKey_ReturnsAlgorithmAndOpenSshFingerprint(string file, string algorithm)
    {
        var key = SshKeyInspector.Inspect(Key(file), passphrase: null);

        Assert.Equal(algorithm, key.Algorithm);
        Assert.Equal(Fingerprint(file), key.Fingerprint);
    }

    [Fact]
    public void Inspect_EncryptedKeyWithPassphrase_Works() =>
        Assert.Equal(Fingerprint("id_ed25519_encrypted"),
            SshKeyInspector.Inspect(Key("id_ed25519_encrypted"), Passphrase).Fingerprint);

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-pass")]
    public void Inspect_EncryptedKeyWithoutRightPassphrase_IsInvalid(string? passphrase)
    {
        var error = Assert.Throws<SshConnectException>(() => SshKeyInspector.Inspect(Key("id_ed25519_encrypted"), passphrase));

        Assert.Equal(SshFailure.InvalidKey, error.Failure);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Inspect_RsaKeyShorterThan2048Bits_IsInvalid()
    {
        // Made here, not a fixture file: a committed private key is a Gitleaks finding.
        using var rsa = System.Security.Cryptography.RSA.Create(1024);
        var key = rsa.ExportRSAPrivateKeyPem();

        var error = Assert.Throws<SshConnectException>(() => SshKeyInspector.Inspect(key, passphrase: null));

        Assert.Equal(SshFailure.InvalidKey, error.Failure);
        Assert.Contains("2048", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(key.Trim().Split('\n')[1], error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not a key")]
    [InlineData("-----BEGIN OPENSSH PRIVATE KEY-----\nAAAA\n-----END OPENSSH PRIVATE KEY-----")]
    public void Inspect_Garbage_IsInvalid(string text)
    {
        var error = Assert.Throws<SshConnectException>(() => SshKeyInspector.Inspect(text, passphrase: null));

        Assert.Equal(SshFailure.InvalidKey, error.Failure);
        Assert.DoesNotContain(text, error.Message, StringComparison.Ordinal);
    }
}
