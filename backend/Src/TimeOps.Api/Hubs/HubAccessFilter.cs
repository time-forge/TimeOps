using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;
using TimeOps.Api.Configs;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Auth;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Terminal;

namespace TimeOps.Api.Hubs;

/// <summary>
/// The workspace rules of the REST endpoints for hub methods: one with a <c>workspaceId</c> parameter needs a role in that
/// workspace, plus its <see cref="PermissionAttribute"/>s. Runs after <see cref="HubActorFilter"/>, which sets the user.
/// </summary>
public sealed class HubAccessFilter : IHubFilter
{
    private const string ErrorFormat = "{0}: {1}";

    public async ValueTask<object?> InvokeMethodAsync(HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        var method = invocationContext.HubMethod;
        var permissions = method.GetCustomAttributes<PermissionAttribute>().ToList();
        var index = Array.FindIndex(method.GetParameters(), p => p.Name == WorkspaceAuthorization.WorkspaceParameter);
        if (index < 0)
        {
            if (permissions.Count > 0) throw new InvalidOperationException($"Hub method '{method.Name}' requires a permission but has no workspace.");
            return await next(invocationContext);
        }

        var workspaceId = (Guid)invocationContext.HubMethodArguments[index]!;
        var access = invocationContext.ServiceProvider.GetRequiredService<IWorkspaceAccessService>();
        var ct = invocationContext.Context.ConnectionAborted;
        // An open connection outlives the sign-in check: a locked user keeps the role, but may not use it.
        var auth = invocationContext.ServiceProvider.GetRequiredService<IAuthService>();
        if (!Guid.TryParse(invocationContext.Context.User?.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) || !await auth.IsActiveAsync(userId, ct))
            return Refuse(method, AuthErrors.SessionExpired);
        if (await invocationContext.ServiceProvider.GetRequiredService<ITwoFactorRequirementService>().IsSetupMissingAsync(userId, ct))
            return Refuse(method, AuthErrors.TwoFactorSetupRequired);
        if (await access.GetRoleAsync(workspaceId, ct) is null) return Refuse(method, WorkspaceErrors.NotFound(workspaceId));
        foreach (var required in permissions)
            if (await access.RequireAsync(workspaceId, required.Permission, ct) is { IsFailed: true } missing)
                return Refuse(method, (AppError)missing.Errors[0]);
        return await next(invocationContext);
    }

    /// <summary>The opening methods of the terminal answer with the error (the UI shows it); others throw.</summary>
    private static TerminalOpenResponse Refuse(MethodInfo method, AppError error) =>
        method.ReturnType == typeof(Task<TerminalOpenResponse>)
            ? new TerminalOpenResponse(null, error.Code, error.Message)
            : throw new HubException(string.Format(ErrorFormat, error.Code, error.Message));
}
