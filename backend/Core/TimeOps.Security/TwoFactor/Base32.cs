using System.Text;

namespace TimeOps.Security.TwoFactor;

/// <summary>RFC 4648 Base32 without padding: the spelling authenticator apps expect for a key.</summary>
internal static class Base32
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private const int BitsPerCharacter = 5;
    private const int BitsPerByte = 8;

    public static string Encode(ReadOnlySpan<byte> data)
    {
        var text = new StringBuilder((data.Length * BitsPerByte + BitsPerCharacter - 1) / BitsPerCharacter);
        int buffer = 0, bits = 0;
        foreach (var value in data)
        {
            buffer = (buffer << BitsPerByte) | value;
            bits += BitsPerByte;
            while (bits >= BitsPerCharacter)
            {
                bits -= BitsPerCharacter;
                text.Append(Alphabet[(buffer >> bits) & 31]);
            }
            buffer &= (1 << bits) - 1;
        }
        if (bits > 0) text.Append(Alphabet[(buffer << (BitsPerCharacter - bits)) & 31]);
        return text.ToString();
    }

    public static byte[] Decode(string text)
    {
        var data = new byte[text.Length * BitsPerCharacter / BitsPerByte];
        int buffer = 0, bits = 0, length = 0;
        foreach (var character in text)
        {
            var value = Alphabet.IndexOf(character, StringComparison.Ordinal);
            if (value < 0) throw new FormatException("Not a Base32 key.");
            buffer = (buffer << BitsPerCharacter) | value;
            bits += BitsPerCharacter;
            if (bits < BitsPerByte) continue;
            bits -= BitsPerByte;
            data[length++] = (byte)(buffer >> bits);
            buffer &= (1 << bits) - 1;
        }
        return data;
    }
}
