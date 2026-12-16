using TimeOps.Api.Configs;
using TimeOps.Application.Features.Profiles;
using TimeOps.Contracts.Profiles;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>A workspace's own profiles (added from templates or written by the user) and YAML validation.</summary>
public sealed class ProfileEndpoints : IEndpoint
{
    public const string Group = "/profiles";
    public const string Tag = "Profiles";
    public const string Root = "/";
    public const string ById = "/{profileId:guid}";
    public const string Validate = "/validate";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;

    public static class Operations
    {
        public const string List = "GetProfiles";
        public const string Get = "GetProfileById";
        public const string Create = "CreateProfile";
        public const string Update = "UpdateProfile";
        public const string Delete = "DeleteProfile";
        public const string ValidateYaml = "ValidateProfile";
    }

    public void Map(RouteGroupBuilder group)
    {
        var profiles = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        profiles.MapGet(Root, async (Guid workspaceId, HttpContext http, IProfileService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId, ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<IReadOnlyList<WorkspaceProfileResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        profiles.MapGet(ById, async (Guid workspaceId, Guid profileId, HttpContext http, IProfileService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, profileId, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<WorkspaceProfileDetailResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        profiles.MapPost(Root, async (Guid workspaceId, CreateProfileRequest request, HttpContext http, IProfileService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CreateAsync(workspaceId, request, ct)))
            .RequirePermission(Permissions.Servers.Edit)
            .WithName(Operations.Create)
            .Produces<ApiResponse<WorkspaceProfileDetailResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        profiles.MapPut(ById, async (Guid workspaceId, Guid profileId, UpdateProfileRequest request, HttpContext http, IProfileService service,
                CancellationToken ct) =>
                ApiResults.FromResult(http, await service.UpdateAsync(workspaceId, profileId, request, ct)))
            .RequirePermission(Permissions.Servers.Edit)
            .WithName(Operations.Update)
            .Produces<ApiResponse<WorkspaceProfileDetailResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        profiles.MapDelete(ById, async (Guid workspaceId, Guid profileId, HttpContext http, IProfileService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, profileId, ct)))
            .RequirePermission(Permissions.Servers.Edit)
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        // Workspace-scoped like the editor that calls it; parsing needs no workspace data.
        profiles.MapPost(Validate, (ValidateProfileRequest request, HttpContext http, IProfileService service) =>
                ApiResults.Ok(http, service.Validate(request)))
            .RequirePermission(Permissions.Servers.Edit)
            .WithName(Operations.ValidateYaml)
            .Produces<ApiResponse<ProfileValidationResponse>>();
    }
}
