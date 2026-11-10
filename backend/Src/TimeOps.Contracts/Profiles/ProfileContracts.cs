namespace TimeOps.Contracts.Profiles;

/// <summary>A profile input. A sensitive input never has a default (entered at run time, never stored).</summary>
public sealed record ProfileInputResponse(string Name, string Type, bool Required, string? Default, bool Sensitive, string? Description);

/// <summary>A template in a list (no YAML). Empty <see cref="SupportedOs"/>/<see cref="SupportedArch"/> = any Linux.</summary>
public sealed record ProfileSummaryResponse(
    string Name,
    string Description,
    IReadOnlyList<string> SupportedOs,
    IReadOnlyList<string> SupportedArch,
    int StepCount);

/// <summary>A template with its YAML (what Add copies and Apply runs).</summary>
public sealed record ProfileTemplateResponse(
    string Name,
    string Description,
    IReadOnlyList<string> SupportedOs,
    IReadOnlyList<string> SupportedArch,
    IReadOnlyList<ProfileInputResponse> Inputs,
    IReadOnlyList<string> Steps,
    string Yaml);

/// <summary>Add a profile to the workspace: its YAML (often a template's) and the template it came from.</summary>
public sealed record CreateProfileRequest(string Yaml, string? SourceTemplate);

/// <summary>Replace a workspace profile's YAML (its name follows <c>metadata.name</c>).</summary>
public sealed record UpdateProfileRequest(string Yaml);

public sealed record ValidateProfileRequest(string Yaml);

/// <summary>
/// A workspace profile in a list. <see cref="ParseError"/>: the stored YAML no longer passes this version's parser (e.g. a
/// stricter rule); the profile still opens so the user can fix it, and runs from it are rejected until then.
/// </summary>
public sealed record WorkspaceProfileResponse(
    Guid Id,
    string Name,
    string Description,
    IReadOnlyList<string> SupportedOs,
    IReadOnlyList<string> SupportedArch,
    int StepCount,
    string? SourceTemplate,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    string? ParseError = null);

public sealed record WorkspaceProfileDetailResponse(
    WorkspaceProfileResponse Profile,
    IReadOnlyList<ProfileInputResponse> Inputs,
    IReadOnlyList<string> Steps,
    string Yaml);

/// <summary>
/// Result of parsing YAML with the engine's strict parser. Invalid: <see cref="Error"/> (and <see cref="Line"/> for a
/// syntax error). Valid: the profile's name, inputs and step names (the run form is built from them).
/// </summary>
public sealed record ProfileValidationResponse(
    bool Valid,
    string? Error,
    int? Line,
    string? Name,
    IReadOnlyList<ProfileInputResponse> Inputs,
    IReadOnlyList<string> Steps);
