namespace TimeOps.Kubernetes.Secrets;

/// <summary>Finds known values (workspace variables: ordinary text, often short) in text.</summary>
internal static class ValueText
{
    /// <summary>A piece of a text: one of the values, or what stands between them.</summary>
    public readonly record struct Piece(string Text, bool IsValue);

    /// <summary>The text cut at every value, left to right, the longest value first where several start.</summary>
    /// <param name="accept">Refuses a hit by its position (null = every hit counts).</param>
    public static IEnumerable<Piece> Split(string text, IEnumerable<string> values, Func<int, string, bool>? accept = null)
    {
        var byFirst = values.Where(v => v.Length > 0).Distinct(StringComparer.Ordinal)
            .GroupBy(v => v[0]).ToDictionary(g => g.Key, g => g.OrderByDescending(v => v.Length).ToArray());
        var literal = 0;
        for (var at = 0; at < text.Length;)
        {
            var hit = byFirst.TryGetValue(text[at], out var candidates)
                ? candidates.FirstOrDefault(v => string.CompareOrdinal(text, at, v, 0, v.Length) == 0 && (accept is null || accept(at, v)))
                : null;
            if (hit is null)
            {
                at++;
                continue;
            }
            if (at > literal) yield return new Piece(text[literal..at], false);
            yield return new Piece(hit, true);
            at += hit.Length;
            literal = at;
        }
        if (literal < text.Length) yield return new Piece(text[literal..], false);
    }

    /// <summary>
    /// The values <paramref name="text"/> holds, in order. One shorter than <see cref="ValueMask.MinLength"/> counts as the
    /// whole text, and with <paramref name="shortInside"/> also inside it when it is not part of a longer number or word
    /// (<c>30</c> in <c>30s</c>, not in <c>130</c>).
    /// </summary>
    public static IReadOnlyList<string> Held(string text, IReadOnlyCollection<string> values, bool shortInside) =>
        [.. Split(text, values, (at, v) => v.Length >= ValueMask.MinLength || v.Length == text.Length || (shortInside && StandsAlone(text, at, v)))
            .Where(p => p.IsValue).Select(p => p.Text)];

    private static bool StandsAlone(string text, int at, string value) =>
        (at == 0 || !SameWord(text[at - 1], value[0])) && (at + value.Length == text.Length || !SameWord(value[^1], text[at + value.Length]));

    private static bool SameWord(char a, char b) => (char.IsDigit(a) && char.IsDigit(b)) || (char.IsLetter(a) && char.IsLetter(b));
}
