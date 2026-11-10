using TimeOps.Application.Features.Profiles;
using TimeOps.Contracts.Profiles;

namespace TimeOps.Api.Endpoints;

/// <summary>Profile templates (global: they ship with TimeOps today, from a cloud catalog later). Read-only.</summary>
public sealed class ProfileTemplateEndpoints : IEndpoint
{
    public const string Group = "/profile-templates";
    public const string Tag = "Profile templates";
    public const string Root = "/";
    public const string ByName = "/{name}";

    public static class Operations
    {
        public const string List = "GetProfileTemplates";
        public const string Get = "GetProfileTemplate";
    }

    public void Map(RouteGroupBuilder group)
    {
        var templates = group.MapGroup(Group).WithTags(Tag);

        templates.MapGet(Root, async (string? search, HttpContext http, IProfileTemplateService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(search, ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<IReadOnlyList<ProfileSummaryResponse>>>();

        templates.MapGet(ByName, async (string name, HttpContext http, IProfileTemplateService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(name, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<ProfileTemplateResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);
    }
}
