using Microsoft.AspNetCore.Authorization;
using TimeOps.Application.Features.Workspaces;

namespace TimeOps.Api.Configs;

/// <summary>
/// The user is a system admin now, read from the database. Not <c>RequireRole</c>: the cookie keeps the roles of the
/// sign-in, so someone who lost the role could go on using it.
/// </summary>
public sealed class SystemAdminRequirement : IAuthorizationRequirement;

public sealed class SystemAdminHandler(IWorkspaceAccessService access, IHttpContextAccessor http) : AuthorizationHandler<SystemAdminRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, SystemAdminRequirement requirement)
    {
        if (await access.IsSystemAdminAsync(http.HttpContext?.RequestAborted ?? CancellationToken.None)) context.Succeed(requirement);
    }
}
