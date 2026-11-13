namespace TimeOps.Contracts.Secrets;

/// <param name="Name">Normalized to UPPER_SNAKE_CASE (trim; '-', spaces and '.' become '_'); must start with a letter.</param>
/// <param name="Value">Stored encrypted, byte for byte (never trimmed), ≤ 32000 UTF-8 bytes; never returned.</param>
/// <param name="GroupId">The secret group; null = the workspace's default group. Names are unique per group.</param>
public sealed record CreateSecretRequest(string Name, string Value, string? Description, Guid? GroupId = null);

/// <param name="Value">A new value (the version grows); null keeps the current one.</param>
/// <param name="Description">Replaces the description; null clears it.</param>
public sealed record UpdateSecretRequest(string? Value, string? Description);

/// <summary>
/// An application that resolves the secret (references its name and no later attached group holds it), and the version its
/// last successful apply used (null: never applied with this secret).
/// </summary>
/// <param name="Environment">Its environment: "save and apply" leaves protected ones unchecked by default.</param>
public sealed record SecretUsageResponse(Guid AppId, string AppName, string? ClusterName, int? AppliedVersion,
    TimeOps.Contracts.Apps.AppEnvironmentResponse? Environment = null);

/// <summary>A workspace secret without its value (the value is write-only).</summary>
public sealed record WorkspaceSecretResponse(
    Guid Id,
    string Name,
    string? Description,
    int Version,
    DateTime CreatedAt,
    string CreatedBy,
    DateTime? UpdatedAt,
    string? UpdatedBy,
    IReadOnlyList<SecretUsageResponse> UsedBy,
    Guid GroupId,
    string GroupName);

/// <summary>"Save and apply": re-apply these applications (their last successful apply) with the secret's current value.</summary>
public sealed record ApplySecretRequest(IReadOnlyList<Guid> AppIds);

public enum SecretApplyItemStatus
{
    /// <summary>Waits for its cluster: applications of one cluster apply one after another.</summary>
    Pending,
    /// <summary>Its run was started (<see cref="SecretApplyResultResponse.RunId"/>).</summary>
    Started,
    /// <summary>Not applied; <see cref="SecretApplyResultResponse.Reason"/> says why (never applied, does not use the secret…).</summary>
    Skipped,
}

/// <summary>One requested application, in request order.</summary>
public sealed record SecretApplyResultResponse(Guid AppId, string? AppName, SecretApplyItemStatus Status, Guid? RunId, string? Reason);
