using FluentResults;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Profiles;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Profiles;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Provisioning.Profiles;

namespace TimeOps.Infra.Services.Profiles;

public sealed class ProfileService(
    IProfileRepository profiles,
    IWorkspaceRepository workspaces,
    IValidator<CreateProfileRequest> createValidator,
    IValidator<UpdateProfileRequest> updateValidator,
    TimeProvider time) : IProfileService
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<IReadOnlyList<WorkspaceProfileResponse>>> ListAsync(Guid workspaceId, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        return Result.Ok<IReadOnlyList<WorkspaceProfileResponse>>((await profiles.ListAsync(workspaceId, ct))
            .Select(p =>
            {
                var (profile, error) = Parsed(p);
                return p.ToResponse(profile, error);
            }).ToList());
    }

    public async Task<Result<WorkspaceProfileDetailResponse>> GetAsync(Guid workspaceId, Guid profileId, CancellationToken ct)
    {
        var entity = await profiles.FindAsync(workspaceId, profileId, ct);
        if (entity is null) return ProfileErrors.NotFound(profileId);
        var (profile, error) = Parsed(entity);
        return entity.ToDetail(profile, error);
    }

    public async Task<Result<WorkspaceProfileDetailResponse>> CreateAsync(Guid workspaceId, CreateProfileRequest request, CancellationToken ct)
    {
        var validation = await createValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);

        var parsed = ProfileYaml.Parse(request.Yaml);
        if (parsed.IsFailed) return parsed.ToResult();
        var profile = parsed.Value;
        if (await profiles.NameExistsAsync(workspaceId, profile.Name, null, ct)) return ProfileErrors.NameTaken(profile.Name);

        var entity = new ProvisionProfile(workspaceId, profile.Name, profile.Description, request.Yaml, profile.ContentHash,
            string.IsNullOrWhiteSpace(request.SourceTemplate) ? null : request.SourceTemplate.Trim(), Now);
        await profiles.AddAsync(entity, ct);
        if (!await profiles.TrySaveChangesAsync(ct)) return ProfileErrors.NameTaken(profile.Name);
        return entity.ToDetail(profile);
    }

    public async Task<Result<WorkspaceProfileDetailResponse>> UpdateAsync(Guid workspaceId, Guid profileId, UpdateProfileRequest request,
        CancellationToken ct)
    {
        var validation = await updateValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        var entity = await profiles.FindAsync(workspaceId, profileId, ct);
        if (entity is null) return ProfileErrors.NotFound(profileId);
        var parsed = ProfileYaml.Parse(request.Yaml);
        if (parsed.IsFailed) return parsed.ToResult();
        var profile = parsed.Value;
        if (await profiles.NameExistsAsync(workspaceId, profile.Name, profileId, ct)) return ProfileErrors.NameTaken(profile.Name);

        entity.Update(profile.Name, profile.Description, request.Yaml, profile.ContentHash, Now);
        if (!await profiles.TrySaveChangesAsync(ct)) return ProfileErrors.NameTaken(profile.Name);
        return entity.ToDetail(profile);
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid profileId, CancellationToken ct)
    {
        var entity = await profiles.FindAsync(workspaceId, profileId, ct);
        if (entity is null) return ProfileErrors.NotFound(profileId);
        profiles.Delete(entity);
        await profiles.SaveChangesAsync(ct);
        return Result.Ok();
    }

    public ProfileValidationResponse Validate(ValidateProfileRequest request) => ProfileYaml.Validate(request.Yaml ?? "");

    /// <summary>
    /// The stored YAML was valid when saved, but a newer parser may be stricter: report the error instead of failing, so
    /// the list still loads and the profile opens in the editor to be fixed.
    /// </summary>
    private static (Profile? Profile, string? Error) Parsed(ProvisionProfile entity)
    {
        try
        {
            return (ProfileParser.Parse(entity.Yaml, ProfileYaml.Source), null);
        }
        catch (ProfileFormatException error)
        {
            return (null, error.Message);
        }
    }
}
