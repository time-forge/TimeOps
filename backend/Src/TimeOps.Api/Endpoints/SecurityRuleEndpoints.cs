using TimeOps.Api.Configs;
using TimeOps.Application.Features.SecurityRules;
using TimeOps.Contracts.SecurityRules;

namespace TimeOps.Api.Endpoints;

/// <summary>The rules for requests to TimeOps itself: system admins only.</summary>
public sealed class SecurityRuleEndpoints : IEndpoint
{
    public const string Group = "/security-rules";
    public const string Tag = "Security rules";
    public const string ById = "/{ruleId:guid}";

    public static class Operations
    {
        public const string List = "ListSecurityRules";
        public const string Create = "CreateSecurityRule";
        public const string Update = "UpdateSecurityRule";
        public const string Delete = "DeleteSecurityRule";
    }

    public void Map(RouteGroupBuilder group)
    {
        var rules = group.MapGroup(Group).WithTags(Tag).RequireAuthorization(Policies.SystemAdmin);

        rules.MapGet("", async (HttpContext http, ISecurityRuleService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<SecurityRuleListResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden);

        rules.MapPost("", async (CreateSecurityRuleRequest request, HttpContext http, ISecurityRuleService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CreateAsync(request, ct)))
            .WithName(Operations.Create)
            .Produces<ApiResponse<SecurityRuleResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        rules.MapPut(ById, async (Guid ruleId, UpdateSecurityRuleRequest request, HttpContext http, ISecurityRuleService service,
                CancellationToken ct) =>
                ApiResults.FromResult(http, await service.UpdateAsync(ruleId, request, ct)))
            .WithName(Operations.Update)
            .Produces<ApiResponse<SecurityRuleResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        rules.MapDelete(ById, async (Guid ruleId, HttpContext http, ISecurityRuleService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(ruleId, ct)))
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);
    }
}
