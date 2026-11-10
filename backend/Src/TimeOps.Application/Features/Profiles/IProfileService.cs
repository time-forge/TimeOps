using FluentResults;
using TimeOps.Contracts.Profiles;

namespace TimeOps.Application.Features.Profiles;

/// <summary>A workspace's own profiles (YAML in the database). Names come from <c>metadata.name</c>, unique per workspace.</summary>
public interface IProfileService
{
    Task<Result<IReadOnlyList<WorkspaceProfileResponse>>> ListAsync(Guid workspaceId, CancellationToken ct);

    Task<Result<WorkspaceProfileDetailResponse>> GetAsync(Guid workspaceId, Guid profileId, CancellationToken ct);

    Task<Result<WorkspaceProfileDetailResponse>> CreateAsync(Guid workspaceId, CreateProfileRequest request, CancellationToken ct);

    Task<Result<WorkspaceProfileDetailResponse>> UpdateAsync(Guid workspaceId, Guid profileId, UpdateProfileRequest request, CancellationToken ct);

    Task<Result> DeleteAsync(Guid workspaceId, Guid profileId, CancellationToken ct);

    /// <summary>Never fails: an invalid YAML is a <see cref="ProfileValidationResponse"/> with <c>Valid = false</c>.</summary>
    ProfileValidationResponse Validate(ValidateProfileRequest request);
}
