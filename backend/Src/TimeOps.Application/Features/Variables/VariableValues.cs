using System.Text.Json;
using System.Text.Json.Serialization;

namespace TimeOps.Application.Features.Variables;

/// <summary>What a run applied for a variable name: its group and value (variables are not secret).</summary>
public sealed record AppliedVariable(
    [property: JsonPropertyName(AppliedVariable.GroupField)] Guid GroupId,
    [property: JsonPropertyName(AppliedVariable.ValueField)] string Value)
{
    public const string GroupField = "group";
    public const string ValueField = "value";
}

/// <summary>The variables a run applied (<c>variable_values_json</c>: JSON name → <c>{ group, value }</c>).</summary>
public static class VariableValues
{
    /// <param name="json">Null or empty (a run that resolved none, or from before variables) reads as no variables.</param>
    public static IReadOnlyDictionary<string, AppliedVariable> Read(string? json) =>
        string.IsNullOrEmpty(json) ? new Dictionary<string, AppliedVariable>() : JsonSerializer.Deserialize<Dictionary<string, AppliedVariable>>(json) ?? [];

    public static string Write(IReadOnlyDictionary<string, AppliedVariable> applied) =>
        JsonSerializer.Serialize(applied.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => p.Value));
}
