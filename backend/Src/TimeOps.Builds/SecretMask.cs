namespace TimeOps.Builds;

/// <summary>
/// Replaces secret values in log lines and error messages with <see cref="Mask"/>. BuildKit does not mask what a <c>RUN</c>
/// step prints, so the engine does. A multi-line value is also masked line by line (the log arrives per line). Values
/// shorter than <see cref="MinLength"/> are not masked: they would hide ordinary text and protect nothing.
/// </summary>
internal sealed class SecretMask
{
    public const string Mask = "***";
    public const int MinLength = 4;

    private readonly string[] _values;

    public SecretMask(IEnumerable<string> values)
    {
        _values = values
            .SelectMany(v => v.ReplaceLineEndings("\n").Split('\n').Append(v))
            .Select(v => v.Trim())
            .Where(v => v.Length >= MinLength)
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(v => v.Length) // a value containing another is replaced first
            .ToArray();
    }

    public string Apply(string text)
    {
        foreach (var value in _values)
            if (text.Contains(value, StringComparison.Ordinal)) text = text.Replace(value, Mask, StringComparison.Ordinal);
        return text;
    }
}
