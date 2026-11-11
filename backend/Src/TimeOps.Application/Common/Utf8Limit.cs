using System.Text;
using FluentValidation;

namespace TimeOps.Application.Common;

/// <summary>
/// Size limits in UTF-8 bytes for text that is encrypted (the ciphertext grows with the bytes, not the characters).
/// Text that is not valid UTF-16 (an unpaired surrogate) cannot be encrypted and is refused.
/// </summary>
public static class Utf8Limit
{
    private const string TooLargeMessage = "Must be at most {0} bytes (UTF-8).";
    private const string InvalidMessage = "Contains an invalid character (unpaired UTF-16 surrogate).";

    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The UTF-8 byte count, or null when the text is not valid UTF-16.</summary>
    public static int? ByteCount(string text)
    {
        try
        {
            return Strict.GetByteCount(text);
        }
        catch (EncoderFallbackException)
        {
            return null;
        }
    }

    public static IRuleBuilderOptions<T, string?> MaxUtf8Bytes<T>(this IRuleBuilder<T, string?> rule, int maxBytes) =>
        rule.Must(text => text is null || ByteCount(text) is not null).WithMessage(InvalidMessage)
            .Must(text => text is null || ByteCount(text) is not { } count || count <= maxBytes)
            .WithMessage(string.Format(System.Globalization.CultureInfo.InvariantCulture, TooLargeMessage, maxBytes));

    /// <summary>True when the text is valid UTF-16 and within <paramref name="maxBytes"/>.</summary>
    public static bool Fits(string? text, int maxBytes) => text is null || ByteCount(text) is { } count && count <= maxBytes;
}
