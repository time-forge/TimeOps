using FluentValidation;
using TimeOps.Security.Input;

namespace TimeOps.Application.Common;

/// <summary>
/// Names and descriptions people type and the UI shows (docs/security.md SEC-54, spec 2026-12-18-xss-design): the
/// validator side of <see cref="DisplayTextValidator"/>, the one rule (no control, format or invisible characters: a name must
/// read as what it is; markup is text, React escapes it).
/// </summary>
public static class DisplayTextValidationExtensions
{
    public const string NameMessage = "Must not contain control, invisible or text-direction characters.";
    public const string DescriptionMessage = "Must not contain control, invisible or text-direction characters (line breaks and tabs are fine).";

    public static bool IsSafeName(string? text) => DisplayTextValidator.IsSafeName(text);

    public static bool IsSafeDescription(string? text) => DisplayTextValidator.IsSafeDescription(text);

    /// <summary>For <c>string</c> and <c>string?</c> properties alike (the generic text type keeps nullability warnings away).</summary>
    public static IRuleBuilderOptions<T, TText> SafeName<T, TText>(this IRuleBuilder<T, TText> rule) where TText : IEnumerable<char>? =>
        rule.Must(text => IsSafeName(text as string)).WithMessage(NameMessage);

    public static IRuleBuilderOptions<T, TText> SafeDescription<T, TText>(this IRuleBuilder<T, TText> rule) where TText : IEnumerable<char>? =>
        rule.Must(text => IsSafeDescription(text as string)).WithMessage(DescriptionMessage);
}
