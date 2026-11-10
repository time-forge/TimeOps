using TimeOps.Provisioning.Modules;

namespace TimeOps.Provisioning.Profiles;

public static class ProfileInputTypes
{
    public const string String = "string";
    public const string Int = "int";
    public const string Bool = "bool";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal) { String, Int, Bool };
}

public sealed record ProfileInput(string Name, string Type, bool Required, string? Default, bool Sensitive, string? Description);

public sealed record ProfileStep(
    string Key,
    string Name,
    string? Check,
    string? Run,
    bool Become,
    string? Output,
    bool Sensitive,
    bool VerifyConnectivity,
    int? TimeoutSeconds,
    ModuleCall? Module = null,
    bool ChangedWhenFalse = false,
    int Retries = 0,
    int DelaySeconds = ProfileStep.DefaultDelaySeconds)
{
    public const int DefaultDelaySeconds = 5;
    public const int MaxRetries = 100;
    public const int MaxDelaySeconds = 300;
}

/// <summary>Where a profile may run; empty lists mean "any".</summary>
public sealed record ProfileSupports(IReadOnlyList<string> Os, IReadOnlyList<string> Arch)
{
    public bool Allows(string osId, string arch) =>
        (Os.Count == 0 || Os.Contains(osId, StringComparer.OrdinalIgnoreCase))
        && (Arch.Count == 0 || Arch.Contains(arch, StringComparer.OrdinalIgnoreCase));
}

/// <summary>Idempotent steps for one machine (Ansible: a role). Data, never C# per profile.</summary>
public sealed record Profile(
    string Name,
    string Description,
    ProfileSupports Supports,
    IReadOnlyList<ProfileInput> Inputs,
    IReadOnlyList<ProfileStep> Steps,
    string ContentHash);

/// <summary>A profile file is invalid; the message names the source and the path inside it.</summary>
public sealed class ProfileFormatException(string message, Exception? inner = null, int? line = null) : Exception(message, inner)
{
    /// <summary>1-based line of a YAML syntax error, when known (an editor can mark it).</summary>
    public int? Line { get; } = line;
}

/// <summary>Run inputs do not match the profile; <see cref="Errors"/> maps input name → message.</summary>
public sealed class ProfileInputException(IReadOnlyDictionary<string, string> errors)
    : Exception("Invalid profile inputs: " + string.Join(", ", errors.Keys))
{
    public IReadOnlyDictionary<string, string> Errors { get; } = errors;
}
