using System.Security.Cryptography;
using System.Text;

namespace TimeOps.Infra.Security;

/// <summary>
/// The 32-byte master key and its id (the first 4 bytes of its SHA-256, as hex). The id is stored with what the key
/// encrypts, so a wrong key is named instead of failing as a generic decryption error. <see cref="ToString"/> shows
/// the id only: the key never reaches a log or a message.
/// </summary>
public sealed class MasterKey
{
    public const int Length = 32;
    public const int IdLength = 4;

    private const string NotBase64 = "is not Base64: expected 32 random bytes as Base64 (openssl rand -base64 32).";
    private const string WrongLength = "must be 32 bytes (44 Base64 characters, openssl rand -base64 32); it has {0} bytes.";
    private const string Unreadable = "'{0}' cannot be read ({1}).";

    private readonly byte[] _key;

    private MasterKey(byte[] key)
    {
        _key = key;
        IdBytes = SHA256.HashData(key).AsSpan(0, IdLength).ToArray();
        Id = FormatId(IdBytes);
    }

    /// <summary>8 hex characters, safe to show and log.</summary>
    public string Id { get; }

    public byte[] IdBytes { get; }

    /// <summary>The key itself: only for the cipher.</summary>
    public ReadOnlySpan<byte> Key => _key;

    public override string ToString() => Id;

    public static string FormatId(ReadOnlySpan<byte> idBytes) => Convert.ToHexStringLower(idBytes);

    public static MasterKey FromBytes(ReadOnlySpan<byte> key) =>
        key.Length == Length
            ? new MasterKey(key.ToArray())
            : throw new ArgumentException(string.Format(null, WrongLength, key.Length), nameof(key));

    /// <summary>Parses Base64; <paramref name="problem"/> completes a sentence that starts with the setting's name.</summary>
    public static bool TryParse(string base64, out MasterKey? key, out string? problem)
    {
        key = null;
        var buffer = new byte[base64.Length];
        try
        {
            if (!Convert.TryFromBase64String(base64.Trim(), buffer, out var written))
            {
                problem = NotBase64;
                return false;
            }

            if (written != Length)
            {
                problem = string.Format(null, WrongLength, written);
                return false;
            }

            key = new MasterKey(buffer.AsSpan(0, written).ToArray());
            problem = null;
            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }

    /// <summary>A file with the key as Base64 text, or exactly the 32 raw bytes.</summary>
    public static bool TryReadFile(string path, out MasterKey? key, out string? problem)
    {
        key = null;
        byte[] content;
        try
        {
            content = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            problem = string.Format(null, Unreadable, path, e.GetType().Name);
            return false;
        }

        try
        {
            if (content.Length == Length)
            {
                key = new MasterKey(content.ToArray());
                problem = null;
                return true;
            }

            return TryParse(Encoding.ASCII.GetString(content), out key, out problem);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(content);
        }
    }
}
