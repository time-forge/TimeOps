using System.Collections;
using System.Globalization;
using TimeOps.Provisioning.Profiles;

namespace TimeOps.Provisioning.Modules;

/// <summary>Typed, strict access to a module's YAML arguments; errors name the file and the argument's path.</summary>
public sealed class ModuleArgs(IReadOnlyDictionary<string, object?> values, string source, string path)
{
    private const string True = "true";
    private const string False = "false";

    public bool Has(string name) => values.TryGetValue(name, out var value) && value is not null;

    /// <summary>The argument as parsed (a mapping, list or <see cref="ModuleScalar"/>), for structured values.</summary>
    public object? Raw(string name) => values.GetValueOrDefault(name);

    public string RequiredString(string name) =>
        OptionalString(name) is { Length: > 0 } value ? value : throw Error(name, "is required");

    public string? OptionalString(string name) => values.TryGetValue(name, out var value) switch
    {
        false => null,
        true when value is null => null,
        true when value is string text => text,
        true when value is IEnumerable and not string => throw Error(name, "must be a single value"),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture),
    };

    public IReadOnlyList<string> StringOrList(string name)
    {
        if (!values.TryGetValue(name, out var value) || value is null) throw Error(name, "is required");
        var list = value is IEnumerable items and not string
            ? items.Cast<object?>().Select(i => Convert.ToString(i, CultureInfo.InvariantCulture) ?? "").ToList()
            : [Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""];
        if (list.Count == 0 || list.Any(string.IsNullOrWhiteSpace)) throw Error(name, "must not be empty");
        return list;
    }

    public bool Bool(string name, bool fallback) => OptionalString(name)?.ToLowerInvariant() switch
    {
        null => fallback,
        True => true,
        False => false,
        _ => throw Error(name, "must be true or false"),
    };

    public string OneOf(string name, IReadOnlyList<string> allowed, string fallback)
    {
        var value = OptionalString(name) ?? fallback;
        return allowed.Contains(value, StringComparer.Ordinal) ? value : throw Error(name, $"must be one of {string.Join(", ", allowed)}");
    }

    public void RejectUnknown(params string[] known)
    {
        foreach (var name in values.Keys)
            if (!known.Contains(name, StringComparer.Ordinal)) throw Error(name, "is not an argument of this module");
    }

    public ProfileFormatException Error(string name, string message) => new($"{source}: {path}.{name} {message}");
}
