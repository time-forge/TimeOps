using TimeOps.Contracts.Apps;

namespace TimeOps.Contracts.Variables;

/// <param name="Name">Normalized to UPPER_SNAKE_CASE (trim; '-', spaces and '.' become '_'); must start with a letter.</param>
/// <param name="Value">
/// Not secret: stored in plain text, byte for byte (never trimmed), 1 to 4000 UTF-8 bytes; no control character but tab and
/// line feed, no <c>${{</c>.
/// </param>
/// <param name="GroupId">The variable group; null = the workspace's default group. Names are unique per group.</param>
public sealed record CreateVariableRequest(string Name, string Value, string? Description, Guid? GroupId = null);

/// <param name="Value">A new value; null keeps the current one.</param>
/// <param name="Description">Replaces the description; null clears it.</param>
public sealed record UpdateVariableRequest(string? Value, string? Description);

/// <summary>Where the application using a variable runs.</summary>
public enum VariableUsageRuntime
{
    Cluster,
    Docker,
}

/// <summary>An application that resolves the variable (references its name and no later attached group holds it).</summary>
/// <param name="Location">The cluster's or Docker host's name.</param>
/// <param name="AppliedValue">The value its last successful apply used; null: never applied with this variable.</param>
public sealed record VariableUsageResponse(Guid AppId, string AppName, VariableUsageRuntime Runtime, string? Location, string? AppliedValue,
    AppEnvironmentResponse? Environment = null);

/// <summary>
/// "Save and apply": re-apply these Kubernetes applications (their last successful apply) with the variable's current value.
/// </summary>
public sealed record ApplyVariableRequest(IReadOnlyList<Guid> AppIds);

/// <summary>A variable a run applied.</summary>
/// <param name="GroupName">The group it came from (empty for a deleted group).</param>
public sealed record AppliedVariableResponse(string Name, string GroupName, string Value);

public sealed record WorkspaceVariableResponse(
    Guid Id,
    string Name,
    string? Description,
    string Value,
    DateTime CreatedAt,
    string CreatedBy,
    DateTime? UpdatedAt,
    string? UpdatedBy,
    IReadOnlyList<VariableUsageResponse> UsedBy,
    Guid GroupId,
    string GroupName);
