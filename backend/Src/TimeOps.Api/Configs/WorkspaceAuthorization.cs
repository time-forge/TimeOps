using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Routing.Patterns;
using TimeOps.Application.Features.Workspaces;

namespace TimeOps.Api.Configs;

/// <summary>
/// The user has a role in the workspace of the route. Every route with <c>{workspaceId}</c> gets it
/// (<see cref="WorkspaceAuthorization.RequireWorkspaceAccess"/>); declared by hand only on a write that any member may do.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class WorkspaceMemberAttribute : Attribute, IAuthorizationRequirement, IAuthorizationRequirementData
{
    public IEnumerable<IAuthorizationRequirement> GetRequirements() => [this];
}

/// <summary>
/// The user's role in the workspace of the route holds <paramref name="permission"/>
/// (<see cref="TimeOps.Domains.Entities.Permissions"/>). Several: all of them. On hub methods <see cref="HubAccessFilter"/>
/// reads it, because SignalR ignores <see cref="IAuthorizationRequirementData"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class PermissionAttribute(string permission) : Attribute, IAuthorizationRequirement, IAuthorizationRequirementData
{
    public string Permission { get; } = permission;

    public IEnumerable<IAuthorizationRequirement> GetRequirements() => [this];
}

/// <summary>Declares who may call a workspace endpoint: layer 1 membership (404), layer 2 permission (403).</summary>
public static class WorkspaceAuthorization
{
    public const string WorkspaceParameter = "workspaceId";

    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission) where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new PermissionAttribute(permission));

    /// <summary>A write any member may do (it changes nothing of the workspace).</summary>
    public static TBuilder RequireMember<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new WorkspaceMemberAttribute());

    /// <summary>
    /// Membership on every route of the group with <c>{workspaceId}</c>. A write there that declares nothing, or a
    /// permission on a route without a workspace, throws: <see cref="EndpointAccessCheck"/> makes that stop the start.
    /// </summary>
    public static RouteGroupBuilder RequireWorkspaceAccess(this RouteGroupBuilder group)
    {
        ((IEndpointConventionBuilder)group).Finally(Apply);
        return group;
    }

    private static void Apply(EndpointBuilder endpoint)
    {
        var route = (endpoint as RouteEndpointBuilder)?.RoutePattern;
        var hasPermission = endpoint.Metadata.OfType<PermissionAttribute>().Any();
        if (route?.GetParameter(WorkspaceParameter) is null)
        {
            if (hasPermission) throw Undeclared(endpoint, route, "requires a permission but has no {" + WorkspaceParameter + "} in its route");
            return;
        }
        var member = endpoint.Metadata.OfType<WorkspaceMemberAttribute>().Any();
        var systemAdmin = endpoint.Metadata.OfType<IAuthorizeData>().Any(a => a.Policy == Policies.SystemAdmin);
        var reads = endpoint.Metadata.OfType<HttpMethodMetadata>().LastOrDefault()?.HttpMethods.All(HttpMethods.IsGet) ?? false;
        if (!reads && !hasPermission && !member && !systemAdmin)
            throw Undeclared(endpoint, route, $"changes a workspace but declares no access: add {nameof(RequirePermission)} or {nameof(RequireMember)}");
        if (!member) endpoint.Metadata.Add(new WorkspaceMemberAttribute());
    }

    private static InvalidOperationException Undeclared(EndpointBuilder endpoint, RoutePattern? route, string problem) =>
        new($"Endpoint '{endpoint.DisplayName ?? route?.RawText}' {problem}.");

    internal static Guid? WorkspaceId(this HttpContext? http) =>
        Guid.TryParse(http?.GetRouteValue(WorkspaceParameter)?.ToString(), out var id) ? id : null;
}

/// <summary>
/// Endpoints are built on first use: building them when the host starts turns a missing declaration
/// (<see cref="WorkspaceAuthorization.RequireWorkspaceAccess"/>) into a failed start instead of a failed request.
/// </summary>
public sealed class EndpointAccessCheck(EndpointDataSource endpoints) : IHostedLifecycleService
{
    /// <summary>After the web server's own start, which fills the data source.</summary>
    public Task StartedAsync(CancellationToken cancellationToken)
    {
        _ = endpoints.Endpoints;
        return Task.CompletedTask;
    }

    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>User → role in the route's workspace → permissions, read from the database on every request.</summary>
public sealed class WorkspaceAccessHandler(IWorkspaceAccessService access, IHttpContextAccessor accessor) : IAuthorizationHandler
{
    public async Task HandleAsync(AuthorizationHandlerContext context)
    {
        var members = context.PendingRequirements.OfType<WorkspaceMemberAttribute>().ToList();
        var permissions = context.PendingRequirements.OfType<PermissionAttribute>().ToList();
        if (members.Count + permissions.Count == 0) return;
        var ct = accessor.HttpContext?.RequestAborted ?? CancellationToken.None;
        if (accessor.HttpContext.WorkspaceId() is not { } workspaceId || await access.GetRoleAsync(workspaceId, ct) is null) return;
        foreach (var requirement in members) context.Succeed(requirement);
        if (permissions.Count == 0) return;
        var held = await access.ListPermissionsAsync(workspaceId, ct);
        foreach (var requirement in permissions.Where(r => held.Contains(r.Permission))) context.Succeed(requirement);
    }
}

/// <summary>
/// The error envelope of a refused workspace request: 404 for an outsider, exactly as for a workspace that does not exist,
/// 403 naming the missing permission for a member.
/// </summary>
public sealed class WorkspaceAccessResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        if (authorizeResult.Forbidden && authorizeResult.AuthorizationFailure?.FailedRequirements.ToList() is { } failed
            && context.WorkspaceId() is { } workspaceId)
        {
            if (failed.OfType<WorkspaceMemberAttribute>().Any())
                return ApiResults.Error(context, WorkspaceErrors.NotFound(workspaceId)).ExecuteAsync(context);
            if (failed.OfType<PermissionAttribute>().FirstOrDefault() is { } missing)
                return ApiResults.Error(context, WorkspaceErrors.PermissionRequired(missing.Permission)).ExecuteAsync(context);
        }
        return _default.HandleAsync(next, context, policy, authorizeResult);
    }
}
