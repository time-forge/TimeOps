using System.Text;

namespace TimeOps.Infra.Services.Terminal;

/// <summary>
/// Decodes a byte stream as UTF-8 chunk by chunk: an incomplete multi-byte character at the end of one read is kept
/// for the next one instead of becoming U+FFFD.
/// </summary>
public sealed class Utf8Chunker
{
    private readonly Decoder _decoder = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetDecoder();

    public string Decode(ReadOnlySpan<byte> bytes)
    {
        var chars = new char[_decoder.GetCharCount(bytes, flush: false)];
        var count = _decoder.GetChars(bytes, chars, flush: false);
        return new string(chars, 0, count);
    }
}
