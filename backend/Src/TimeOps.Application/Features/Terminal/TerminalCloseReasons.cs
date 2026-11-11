namespace TimeOps.Application.Features.Terminal;

/// <summary>Why a session ended; sent with the hub's close event (part of the client contract).</summary>
public static class TerminalCloseReasons
{
    /// <summary>The remote shell exited (<c>exit</c>, Ctrl+D).</summary>
    public const string Exited = "exited";

    /// <summary>The user closed it.</summary>
    public const string Closed = "closed";

    /// <summary>The browser connection is gone (never sent: nobody is listening).</summary>
    public const string Disconnected = "disconnected";

    public const string Idle = "idle";

    public const string SignedOut = "signed_out";

    /// <summary>The SSH connection (or the pod's exec stream) failed after the session was open.</summary>
    public const string Lost = "connection_lost";
}
