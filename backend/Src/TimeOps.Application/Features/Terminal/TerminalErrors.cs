using TimeOps.Application.Common;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Application.Features.Terminal;

public static class TerminalErrors
{
    public static class Codes
    {
        public const string SessionNotFound = "TERMINAL_SESSION_NOT_FOUND";
        public const string SessionLimit = "TERMINAL_SESSION_LIMIT";
        public const string InvalidSize = "TERMINAL_INVALID_SIZE";
    }

    /// <summary>Missing, closed, or owned by another connection (indistinguishable on purpose).</summary>
    public static AppError SessionNotFound(Guid sessionId) =>
        AppError.NotFound(Codes.SessionNotFound, $"Terminal session '{sessionId}' was not found.");

    public static AppError SessionLimit =>
        AppError.Conflict(Codes.SessionLimit, "Too many terminals are open. Close one and try again.");

    public static AppError InvalidSize =>
        AppError.BadRequest(Codes.InvalidSize, $"Columns and rows must be between 1 and {TerminalSize.MaxCells}.");
}
