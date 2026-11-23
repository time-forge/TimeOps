using System.Security.Cryptography;

namespace TimeOps.Infra.Security;

/// <summary>
/// AES-256-GCM under the master key. Payload: version (1 byte) | key id (4) | nonce (12) | tag (16) | ciphertext, with
/// fixed associated data so a payload made for another use does not decrypt here. Same layout as ObjectStore's
/// <c>AesGcmSecretProtector</c>.
/// </summary>
public static class MasterKeyCipher
{
    public const byte Version = 1;
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private const int HeaderLength = 1 + MasterKey.IdLength + NonceLength + TagLength;

    private const string TooShort = "The protected data is too short to be a master key payload.";
    private const string UnknownVersion = "The protected data has version {0}; this TimeOps reads version {1}.";
    private const string OtherKey =
        "TimeOps' encryption keys were protected with master key {0}, but the configured " + EncryptionOptions.MasterKeySetting + " is {1}. " +
        "Configure the master key this database was used with.";
    private const string Tampered = "The protected data does not decrypt with master key {0}: it was changed or damaged.";

    public static byte[] Encrypt(MasterKey key, ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> associatedData)
    {
        var output = new byte[HeaderLength + plaintext.Length];
        output[0] = Version;
        key.IdBytes.CopyTo(output, 1);
        var nonce = output.AsSpan(1 + MasterKey.IdLength, NonceLength);
        RandomNumberGenerator.Fill(nonce);
        var tag = output.AsSpan(1 + MasterKey.IdLength + NonceLength, TagLength);
        using var aes = new AesGcm(key.Key, TagLength);
        aes.Encrypt(nonce, plaintext, output.AsSpan(HeaderLength), tag, associatedData);
        return output;
    }

    /// <summary>Decrypts, or throws <see cref="CryptographicException"/> naming the key ids involved (never the key).</summary>
    public static byte[] Decrypt(MasterKey key, ReadOnlySpan<byte> payload, ReadOnlySpan<byte> associatedData)
    {
        if (payload.Length < HeaderLength) throw new CryptographicException(TooShort);
        if (payload[0] != Version) throw new CryptographicException(string.Format(null, UnknownVersion, payload[0], Version));

        var storedId = payload.Slice(1, MasterKey.IdLength);
        if (!storedId.SequenceEqual(key.IdBytes))
            throw new CryptographicException(string.Format(null, OtherKey, MasterKey.FormatId(storedId), key.Id));

        var nonce = payload.Slice(1 + MasterKey.IdLength, NonceLength);
        var tag = payload.Slice(1 + MasterKey.IdLength + NonceLength, TagLength);
        var ciphertext = payload[HeaderLength..];
        var plaintext = new byte[ciphertext.Length];
        try
        {
            using var aes = new AesGcm(key.Key, TagLength);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, associatedData);
        }
        catch (AuthenticationTagMismatchException)
        {
            throw new CryptographicException(string.Format(null, Tampered, key.Id));
        }

        return plaintext;
    }
}
