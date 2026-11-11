using System.Security.Claims;
using TimeOps.Application.Abstractions;

namespace TimeOps.Api.Configs;

/// <summary>The signed-in user of the current request (null outside a request: workers).</summary>
public sealed class HttpCurrentActor(IHttpContextAccessor accessor) : ICurrentActor
{
    public Guid? UserId =>
        Guid.TryParse(accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public string? Name => accessor.HttpContext?.User.Identity?.Name;

    public string? TraceId => accessor.HttpContext is { } http ? ApiResults.TraceId(http) : null;
}
