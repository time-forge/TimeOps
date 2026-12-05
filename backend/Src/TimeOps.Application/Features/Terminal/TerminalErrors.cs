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
        public const string PodNotRunning = "TERMINAL_POD_NOT_RUNNING";
        public const string ContainerNotFound = "TERMINAL_CONTAINER_NOT_FOUND";
        public const string ContainerNotRunning = "TERMINAL_CONTAINER_NOT_RUNNING";
    }

    /// <summary>Missing, closed, or owned by another connection (indistinguishable on purpose).</summary>
    public static AppError SessionNotFound(Guid sessionId) =>
        AppError.NotFound(Codes.SessionNotFound, $"Terminal session '{sessionId}' was not found.");

    public static AppError SessionLimit =>
        AppError.Conflict(Codes.SessionLimit, "Too many terminals are open. Close one and try again.");

    public static AppError PodNotRunning(string ns, string pod) =>
        AppError.Conflict(Codes.PodNotRunning, $"Pod '{ns}/{pod}' is not running, so it has no shell to open.");

    public static AppError ContainerNotRunning(string pod, string container) =>
        AppError.Conflict(Codes.ContainerNotRunning, $"Container '{container}' of pod '{pod}' is not running.");

    /// <summary>A Docker container (exec needs it running).</summary>
    public static AppError DockerContainerNotRunning(string container) =>
        AppError.Conflict(Codes.ContainerNotRunning, $"Container '{container}' is not running.");

    public static AppError ContainerNotFound(string pod, string? container) =>
        AppError.NotFound(Codes.ContainerNotFound, container is null
            ? $"Pod '{pod}' has no container."
            : $"Pod '{pod}' has no container '{container}'.");

    public static AppError InvalidSize =>
        AppError.BadRequest(Codes.InvalidSize, $"Columns and rows must be between 1 and {TerminalSize.MaxCells}.");
}
