using System.Diagnostics;
using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;
using TimeOps.Application.Abstractions;

namespace TimeOps.Api.Configs;

/// <summary>
/// The signed-in user of the current request, or of the hub connection during a hub method call (SignalR invocations
/// have no <c>HttpContext</c>; <see cref="HubActorFilter"/> sets it). Null outside both: workers.
/// </summary>
public sealed class HttpCurrentActor(IHttpContextAccessor accessor) : ICurrentActor
{
    private ClaimsPrincipal? _hubUser;

    private ClaimsPrincipal? User => _hubUser ?? accessor.HttpContext?.User;

    public Guid? UserId => Guid.TryParse(User?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public string? Name => User?.Identity?.Name;

    public string? TraceId => accessor.HttpContext is { } http ? ApiResults.TraceId(http) : Activity.Current?.TraceId.ToString();

    public IPAddress? ClientIp => accessor.HttpContext?.Connection.RemoteIpAddress;

    /// <summary>Called by <see cref="HubActorFilter"/> for the invocation's scope.</summary>
    internal void UseHubUser(ClaimsPrincipal? user) => _hubUser = user;
}

/// <summary>Makes <see cref="ICurrentActor"/> report the hub connection's user inside hub methods (audit actor).</summary>
public sealed class HubActorFilter : IHubFilter
{
    public ValueTask<object?> InvokeMethodAsync(HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        if (invocationContext.ServiceProvider.GetService<ICurrentActor>() is HttpCurrentActor actor)
            actor.UseHubUser(invocationContext.Context.User);
        return next(invocationContext);
    }
}
