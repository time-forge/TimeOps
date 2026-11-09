using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Parameters;

namespace TimeOps.Provisioning.Ssh;

/// <summary>A generated key pair: OpenSSH private key text, "authorized_keys" public line, fingerprint.</summary>
public sealed record GeneratedSshKey(string PrivateKey, string PublicKey, string Fingerprint);

/// <summary>
/// Generates ed25519 key pairs in OpenSSH format (what <c>ssh-keygen -t ed25519</c> writes, unencrypted). Uses
/// BouncyCastle, which SSH.NET already depends on (.NET has no built-in ed25519).
/// </summary>
public static class SshKeyGenerator
{
    private const string KeyType = "ssh-ed25519";
    private const string Magic = "openssh-key-v1\0";
    private const string None = "none";
    private const string Begin = "-----BEGIN OPENSSH PRIVATE KEY-----";
    private const string End = "-----END OPENSSH PRIVATE KEY-----";
    private const int LineLength = 70;
    private const int BlockSize = 8;

    public static GeneratedSshKey GenerateEd25519(string comment)
    {
        var privateKey = new Ed25519PrivateKeyParameters(new Org.BouncyCastle.Security.SecureRandom());
        var seed = privateKey.GetEncoded();
        var publicKey = privateKey.GeneratePublicKey().GetEncoded();

        var publicBlob = Concat(SshString(KeyType), SshString(publicKey));
        var check = RandomNumberGenerator.GetBytes(4);

        // Private section: checkint ×2, key type, public key, private key (seed ‖ public), comment, padding 1,2,3…
        var section = Concat(check, check, SshString(KeyType), SshString(publicKey), SshString(Concat(seed, publicKey)),
            SshString(Encoding.UTF8.GetBytes(comment)));
        var padding = (BlockSize - section.Length % BlockSize) % BlockSize;
        section = Concat(section, Enumerable.Range(1, padding).Select(i => (byte)i).ToArray());

        var body = Concat(Encoding.ASCII.GetBytes(Magic), SshString(None), SshString(None), SshString([]), UInt32(1),
            SshString(publicBlob), SshString(section));
        CryptographicOperations.ZeroMemory(seed);

        var base64 = Convert.ToBase64String(body);
        var lines = Enumerable.Range(0, (base64.Length + LineLength - 1) / LineLength)
            .Select(i => base64.Substring(i * LineLength, Math.Min(LineLength, base64.Length - i * LineLength)));
        var pem = $"{Begin}\n{string.Join('\n', lines)}\n{End}\n";

        return new GeneratedSshKey(pem, $"{KeyType} {Convert.ToBase64String(publicBlob)} {comment}",
            SshKeyInspector.Fingerprint(publicBlob));
    }

    private static byte[] UInt32(int value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)value);
        return bytes;
    }

    private static byte[] SshString(string value) => SshString(Encoding.ASCII.GetBytes(value));

    private static byte[] SshString(byte[] value) => Concat(UInt32(value.Length), value);

    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
}
