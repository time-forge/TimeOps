using TimeOps.Provisioning.Modules;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;

namespace TimeOps.Provisioning.Profiles;

/// <summary>
/// Untyped scalars (module arguments) become <see cref="ModuleScalar"/>, keeping whether they were quoted. A plain
/// <c>null</c>, <c>~</c> or empty value stays null, as before.
/// </summary>
internal sealed class ModuleScalarNodeDeserializer : INodeDeserializer
{
    private static readonly HashSet<string> Nulls = new(StringComparer.Ordinal) { "", "~", "null", "Null", "NULL" };

    public bool Deserialize(IParser reader, Type expectedType, Func<IParser, Type, object?> nestedObjectDeserializer,
        out object? value, ObjectDeserializer rootDeserializer)
    {
        value = null;
        if (expectedType != typeof(object) || !reader.TryConsume<Scalar>(out var scalar)) return false;
        var quoted = scalar.Style is ScalarStyle.SingleQuoted or ScalarStyle.DoubleQuoted or ScalarStyle.Literal or ScalarStyle.Folded;
        value = !quoted && Nulls.Contains(scalar.Value) ? null : new ModuleScalar(scalar.Value, quoted);
        return true;
    }
}
