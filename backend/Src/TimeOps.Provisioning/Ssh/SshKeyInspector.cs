using System.Security.Cryptography;
using System.Text;
using Renci.SshNet;
using Renci.SshNet.Security;

namespace TimeOps.Provisioning.Ssh;

/// <summary>Reads a private key to validate it and describe it without exposing it.</summary>
public static class SshKeyInspector
{
    public const string FingerprintPrefix = "SHA256:";
    public const string Ed25519 = "ed25519";
    public const string Rsa = "rsa";
    public const string Ecdsa = "ecdsa";
    private const string InvalidKeyMessage =
        "The private key could not be read. Check the key text and its passphrase.";
    private const string ShortRsaKeyMessage =
        "RSA keys need at least 2048 bits. Create a new key, preferably Ed25519 (ssh-keygen -t ed25519).";

    public static SshKeyInfo Inspect(string privateKey, string? passphrase)
    {
        using var file = Load(privateKey, passphrase);
        var hostKey = file.HostKeyAlgorithms.First();
        return new SshKeyInfo(AlgorithmFamily(hostKey.Name), Fingerprint(hostKey.Data));
    }

    /// <summary>
    /// Loads the key for SSH.NET; any failure becomes <see cref="SshFailure.InvalidKey"/> without the key text. RSA keys shorter
    /// than 2048 bits are refused here, so a key saved before the limit existed cannot sign in either.
    /// </summary>
    internal static PrivateKeyFile Load(string privateKey, string? passphrase)
    {
        PrivateKeyFile file;
        try
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(privateKey.Trim() + "\n"));
            file = string.IsNullOrEmpty(passphrase) ? new PrivateKeyFile(stream) : new PrivateKeyFile(stream, passphrase);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // The inner exception is dropped on purpose: its message may echo key material.
            throw new SshConnectException(SshFailure.InvalidKey, InvalidKeyMessage);
        }

        if (file.Key is RsaKey && SshAlgorithms.IsTooShort(Rsa, file.Key.KeyLength))
        {
            file.Dispose();
            throw new SshConnectException(SshFailure.InvalidKey, ShortRsaKeyMessage);
        }
        return file;
    }

    /// <summary>OpenSSH fingerprint of a public key blob: "SHA256:" + unpadded base64 of its SHA-256.</summary>
    public static string Fingerprint(byte[] publicKeyBlob) =>
        FingerprintPrefix + Convert.ToBase64String(SHA256.HashData(publicKeyBlob)).TrimEnd('=');

    private static string AlgorithmFamily(string sshName) => sshName switch
    {
        _ when sshName.Contains(Ed25519, StringComparison.Ordinal) => Ed25519,
        _ when sshName.StartsWith(Ecdsa, StringComparison.Ordinal) => Ecdsa,
        _ when sshName.Contains(Rsa, StringComparison.Ordinal) => Rsa,
        _ => sshName,
    };
}
