namespace TimeOps.Contracts.Terminal;

/// <summary>
/// Answer of the terminal hub's <c>Open</c>: the new session id, or the error code and message (failures are returned,
/// not thrown, so the page can branch on the code, e.g. a changed host key).
/// </summary>
public sealed record TerminalOpenResponse(Guid? SessionId, string? ErrorCode, string? ErrorMessage);
