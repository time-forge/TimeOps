using TimeOps.Api.Configs;
using TimeOps.Application.Features.Auth;
using TimeOps.Contracts.Auth;

namespace TimeOps.Api.Endpoints;

/// <summary>Who must use two-factor authentication: system admins only.</summary>
public sealed class TwoFactorRequirementEndpoints : IEndpoint
{
    public const string Group = "/admin/settings/two-factor";
    public const string Tag = "Settings";
    public const string Root = "";

    public static class Operations
    {
        public const string Get = "GetTwoFactorRequirement";
        public const string Update = "UpdateTwoFactorRequirement";
    }

    public void Map(RouteGroupBuilder group)
    {
        var settings = group.MapGroup(Group).WithTags(Tag).RequireAuthorization(Policies.SystemAdmin);

        settings.MapGet(Root, async (HttpContext http, ITwoFactorRequirementService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<TwoFactorRequirementResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden);

        settings.MapPut(Root, async (
                UpdateTwoFactorRequirementRequest request, HttpContext http, ITwoFactorRequirementService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.UpdateAsync(request, ct)))
            .WithName(Operations.Update)
            .Produces<ApiResponse<TwoFactorRequirementResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);
    }
}
