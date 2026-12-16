using System.Security.Claims;
using TimeOps.Api.Configs;
using TimeOps.Application.Features.Environments;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Environments;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>Environments of a workspace: stages applications are labelled with, their order and placement rules.</summary>
public sealed class EnvironmentEndpoints : IEndpoint
{
    public const string Group = "/environments";
    public const string Tag = "Environments";
    public const string Root = "/";
    public const string ById = "/{environmentId:guid}";
    public const string Order = "/order";
    public const string Match = "/match";
    public const string MatchDockerHost = "/match/docker-host";
    /// <summary>Audit column value when the request has no user name (never happens behind the session cookie).</summary>
    private const string UnknownUser = "unknown";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;

    public static class Operations
    {
        public const string List = "GetEnvironments";
        public const string Get = "GetEnvironment";
        public const string Create = "CreateEnvironment";
        public const string Update = "UpdateEnvironment";
        public const string Reorder = "ReorderEnvironments";
        public const string Delete = "DeleteEnvironment";
        public const string Match = "MatchEnvironment";
        public const string MatchDockerHost = "MatchEnvironmentForDockerHost";
    }

    public void Map(RouteGroupBuilder group)
    {
        var environments = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        environments.MapGet(Root, async (Guid workspaceId, HttpContext http, IEnvironmentService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId, ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<IReadOnlyList<EnvironmentResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        environments.MapGet(Match, async (Guid workspaceId, Guid clusterId, string @namespace, HttpContext http, IEnvironmentService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.MatchAsync(workspaceId, clusterId, @namespace, ct)))
            .WithName(Operations.Match)
            .Produces<ApiResponse<EnvironmentMatchResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        environments.MapGet(MatchDockerHost, async (Guid workspaceId, Guid dockerHostId, HttpContext http, IEnvironmentService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.MatchDockerHostAsync(workspaceId, dockerHostId, ct)))
            .WithName(Operations.MatchDockerHost)
            .Produces<ApiResponse<EnvironmentMatchResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        environments.MapGet(ById, async (Guid workspaceId, Guid environmentId, HttpContext http, IEnvironmentService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, environmentId, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<EnvironmentResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        environments.MapPost(Root, async (Guid workspaceId, CreateEnvironmentRequest request, HttpContext http, IEnvironmentService service,
                    ClaimsPrincipal user, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CreateAsync(workspaceId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Environments.Edit)
            .WithName(Operations.Create)
            .Produces<ApiResponse<EnvironmentResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        environments.MapPut(Order, async (Guid workspaceId, ReorderEnvironmentsRequest request, HttpContext http, IEnvironmentService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ReorderAsync(workspaceId, request, ct)))
            .RequirePermission(Permissions.Environments.Edit)
            .WithName(Operations.Reorder)
            .Produces<ApiResponse<IReadOnlyList<EnvironmentResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        environments.MapPut(ById, async (Guid workspaceId, Guid environmentId, UpdateEnvironmentRequest request, HttpContext http,
                    IEnvironmentService service, ClaimsPrincipal user, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.UpdateAsync(workspaceId, environmentId, request, user.Identity?.Name ?? UnknownUser,
                    ct)))
            .RequirePermission(Permissions.Environments.Edit)
            .WithName(Operations.Update)
            .Produces<ApiResponse<EnvironmentResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        environments.MapDelete(ById, async (Guid workspaceId, Guid environmentId, HttpContext http, IEnvironmentService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, environmentId, ct)))
            .RequirePermission(Permissions.Environments.Edit)
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);
    }
}
