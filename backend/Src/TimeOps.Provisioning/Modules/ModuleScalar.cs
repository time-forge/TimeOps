namespace TimeOps.Provisioning.Modules;

/// <summary>
/// A scalar of a module's arguments as written in the profile. <see cref="Quoted"/> keeps YAML's meaning: <c>"1.10"</c>
/// is a string, plain <c>1.10</c> a number (Helm values need the difference). Every other module reads it as text.
/// </summary>
public sealed record ModuleScalar(string Value, bool Quoted)
{
    public override string ToString() => Value;
}
