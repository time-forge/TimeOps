using System.Text;

namespace TimeOps.Kubernetes.Secrets;

/// <summary>A workspace variable's value in this run, and the values earlier applies of the application used for it.</summary>
public sealed record VariableSpelling(string Current, IReadOnlyCollection<string> Earlier);

/// <summary>
/// What a key of an existing Secret gets when workspace variables may stand in it. Charts generate passwords on every
/// render, so the cluster's value normally stays; a secret-store value overrules that, but a variable is ordinary text
/// (a host, <c>info</c>): finding one must not replace the password next to it. Only the variable's part changes.
/// </summary>
/// <param name="generated">The render may hold generated values (helm). False = plain YAML: what the source says is all there is.</param>
public sealed class VariableMerge(IReadOnlyCollection<VariableSpelling> variables, bool generated)
{
    /// <summary>More readings of one text than this: give up (the cluster's value stays).</summary>
    private const int MaxReadings = 256;

    /// <param name="substituted">TimeOps replaced a variable reference in this key itself (<see cref="Manifests.Manifest.VariableKeys"/>).</param>
    /// <returns>The text to apply, or null to keep <paramref name="live"/>.</returns>
    public string? Merge(string rendered, string live, bool substituted)
    {
        if (!generated) return substituted ? rendered : null;
        if (variables.Any(v => v.Current == rendered) || DiffersOnlyInVariables(rendered, live)) return rendered;
        return Update(rendered, live);
    }

    /// <summary>The live text is the rendered one with earlier (or the same) values: nothing in it was generated.</summary>
    private bool DiffersOnlyInVariables(string rendered, string live)
    {
        var spellings = variables.GroupBy(v => v.Current, StringComparer.Ordinal).ToDictionary(g => g.Key,
            g => g.SelectMany(v => v.Earlier).Append(g.Key).Where(s => s.Length > 0).Distinct(StringComparer.Ordinal).ToArray(), StringComparer.Ordinal);
        var ends = new HashSet<int> { 0 };
        foreach (var piece in ValueText.Split(rendered, spellings.Keys))
        {
            string[] readings = piece.IsValue ? spellings[piece.Text] : [piece.Text];
            ends = [.. ends.SelectMany(at => readings.Where(r => string.CompareOrdinal(live, at, r, 0, r.Length) == 0).Select(r => at + r.Length))];
            if (ends.Count is 0 or > MaxReadings) return false;
        }
        return ends.Contains(live.Length);
    }

    /// <summary>
    /// The live text with each earlier value replaced by the current one; null when nothing changes or it is not certain
    /// which part is the variable: a value also stands elsewhere in the text, belongs to two variables, or is too short.
    /// </summary>
    private string? Update(string rendered, string live)
    {
        var current = new Dictionary<string, string?>(StringComparer.Ordinal); // spelling → value now; null = not certain
        foreach (var v in variables)
            foreach (var spelling in v.Earlier.Append(v.Current).Where(s => s.Length >= ValueMask.MinLength).Distinct(StringComparer.Ordinal))
            {
                var now = v.Current.Length >= ValueMask.MinLength ? v.Current : null;
                current[spelling] = current.TryGetValue(spelling, out var other) && other != now ? null : now;
            }

        var result = new StringBuilder();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var piece in ValueText.Split(live, current.Keys))
        {
            if (!piece.IsValue)
            {
                result.Append(piece.Text);
                continue;
            }
            if (current[piece.Text] is not { } now) return null;
            result.Append(now);
            counts[now] = counts.GetValueOrDefault(now) + 1;
        }
        foreach (var piece in ValueText.Split(rendered, current.Values.OfType<string>()).Where(p => p.IsValue))
            counts[piece.Text] = counts.GetValueOrDefault(piece.Text) - 1;
        var merged = result.ToString();
        return counts.Values.Any(c => c != 0) || merged == live ? null : merged;
    }
}
