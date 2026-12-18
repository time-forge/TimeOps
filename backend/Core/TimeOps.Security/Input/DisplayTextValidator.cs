using System.Buffers;
using System.Globalization;
using System.Text;

namespace TimeOps.Security.Input;

/// <summary>
/// Text people type that others read later (names, descriptions): it must show what it is. Read by code point, so characters
/// outside the BMP (surrogate pairs) are judged as themselves, and refused by Unicode category rather than by a hand-made
/// list: control (<c>Cc</c>: escape sequences, NUL), format (<c>Cf</c>: bidirectional overrides, isolates and marks that
/// reorder text, zero-width spaces, BOM, soft hyphen, tag characters that hide text from people but not from AI agents),
/// line and paragraph separators, unassigned, private use, and lone surrogates. Kept: every letter, mark, digit, symbol and
/// space of every script, and the zero-width joiner that builds emoji. A description may also hold line breaks and tabs.
/// </summary>
public static class DisplayTextValidator
{
    private const int ZeroWidthJoiner = 0x200D;
    private const int LineFeed = '\n';
    private const int CarriageReturn = '\r';
    private const int Tab = '\t';

    /// <summary>True when <paramref name="text"/> shows what it is; null is left to the caller's required check.</summary>
    public static bool IsSafeName(string? text) => IsSafe(text, allowLineBreaks: false);

    /// <summary>As <see cref="IsSafeName"/>, with line breaks and tabs allowed.</summary>
    public static bool IsSafeDescription(string? text) => IsSafe(text, allowLineBreaks: true);

    private static bool IsSafe(string? text, bool allowLineBreaks)
    {
        if (text is null) return true;
        var rest = text.AsSpan();
        while (!rest.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(rest, out var rune, out var used) != OperationStatus.Done) return false; // lone surrogate
            rest = rest[used..];
            if (rune.Value == ZeroWidthJoiner) continue;
            if (allowLineBreaks && rune.Value is LineFeed or CarriageReturn or Tab) continue;
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator or UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse
                or UnicodeCategory.Surrogate)
                return false;
        }
        return true;
    }
}
