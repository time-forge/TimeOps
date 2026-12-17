using System.Net;

namespace TimeOps.Application.Abstractions;

/// <summary>
/// Who is acting in this scope: the signed-in user for Api requests (implemented by the Api host from the request),
/// nobody for workers and startup (then <see cref="UserId"/> and <see cref="Name"/> are null). Hosts without users
/// (CLI) register <see cref="NoActor"/>.
/// </summary>
public interface ICurrentActor
{
    Guid? UserId { get; }

    string? Name { get; }

    /// <summary>W3C trace id of the current request, when there is one.</summary>
    string? TraceId { get; }

    /// <summary>The address the current request came from (the real client's, not a trusted proxy's); null without one.</summary>
    IPAddress? ClientIp => null;
}

/// <summary>No user (workers, CLI, tests without a request).</summary>
public sealed class NoActor : ICurrentActor
{
    public Guid? UserId => null;

    public string? Name => null;

    public string? TraceId => System.Diagnostics.Activity.Current?.TraceId.ToString();
}
