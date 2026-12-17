using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace TimeOps.Security.TwoFactor;

/// <summary>
/// Time-based one-time passwords (RFC 6238) with the values every authenticator app supports: HMAC-SHA1, 6 digits, 30
/// seconds. It computes only: the caller keeps the key (encrypted) and the last used step.
/// </summary>
public static class Totp
{
    public const int Digits = 6;
    public const int StepSeconds = 30;

    /// <summary>Steps accepted before and after the current one, for a clock that is a little off.</summary>
    public const int ToleranceSteps = 1;

    private const int KeyBytes = 20;
    private const int CodeRange = 1_000_000;

    /// <summary>A new random key, in Base32.</summary>
    public static string CreateKey() => Base32.Encode(RandomNumberGenerator.GetBytes(KeyBytes));

    public static long StepAt(DateTime utcNow) => new DateTimeOffset(utcNow, TimeSpan.Zero).ToUnixTimeSeconds() / StepSeconds;

    public static string Compute(string key, long step)
    {
        Span<byte> counter = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        Span<byte> hash = stackalloc byte[HMACSHA1.HashSizeInBytes];
        HMACSHA1.HashData(Base32.Decode(key), counter, hash);

        // RFC 4226 "dynamic truncation": the last four bits choose which 31 bits become the code.
        var offset = hash[^1] & 0x0F;
        var number = BinaryPrimitives.ReadInt32BigEndian(hash[offset..]) & int.MaxValue;
        return (number % CodeRange).ToString($"D{Digits}", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The step <paramref name="code"/> belongs to, or null when it is wrong, too old or not newer than
    /// <paramref name="lastUsedStep"/>. The caller stores the step before it accepts the code, so a code works once.
    /// Spaces are ignored: apps show "123 456".
    /// </summary>
    public static long? Match(string key, string code, DateTime utcNow, long? lastUsedStep)
    {
        var typed = Encoding.UTF8.GetBytes(code.Replace(" ", "", StringComparison.Ordinal));
        var current = StepAt(utcNow);
        long? match = null;
        for (var step = current - ToleranceSteps; step <= current + ToleranceSteps; step++)
        {
            var isSame = CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Compute(key, step)), typed);
            if (isSame && !(step <= lastUsedStep)) match = step;
        }
        return match;
    }

    /// <summary>What the QR code holds; apps show <paramref name="issuer"/> and <paramref name="account"/>.</summary>
    public static string CreateUri(string issuer, string account, string key)
    {
        var name = Uri.EscapeDataString(issuer);
        return $"otpauth://totp/{name}:{Uri.EscapeDataString(account)}?secret={key}&issuer={name}&digits={Digits}&period={StepSeconds}";
    }
}
