using FluentValidation.Results;
using TimeOps.Application.Common;

namespace TimeOps.Application.Features.Servers;

public static class ServerErrors
{
    public static class Codes
    {
        public const string NotFound = "SERVER_NOT_FOUND";
        public const string NameTaken = "SERVER_NAME_TAKEN";
        public const string CredentialNameTaken = "SERVER_CREDENTIAL_NAME_TAKEN";
        public const string HostKeyMismatch = "SERVER_HOST_KEY_MISMATCH";
        public const string ConnectionFailed = "SERVER_CONNECTION_FAILED";
        public const string UnsupportedOs = "SERVER_UNSUPPORTED_OS";
        public const string InvalidKey = "SERVER_INVALID_KEY";
        public const string CredentialNeeded = "SERVER_CREDENTIAL_NEEDED";
        public const string InCluster = "SERVER_IN_CLUSTER";
        public const string HasDockerHost = "SERVER_HAS_DOCKER_HOST";
    }

    /// <summary>Field the invalid-key error is attached to (UI shows it under the key textarea).</summary>
    public const string PrivateKeyField = "auth.privateKey";

    private const int BadGateway = 502;
    private const int BadRequest = 400;

    /// <summary>A stored secret is only sent to the host (and pinned key) it was saved for.</summary>
    public static AppError CredentialNeeded =>
        AppError.BadRequest(Codes.CredentialNeeded,
            "Enter the password or key again: a saved credential is only used for the host and port it was saved for.");

    public static AppError InCluster(string name) =>
        AppError.Conflict(Codes.InCluster, $"Server '{name}' is a node of a cluster. Delete the cluster first.");

    public static AppError HasDockerHost(string name) =>
        AppError.Conflict(Codes.HasDockerHost, $"Server '{name}' is a Docker host. Delete the Docker host first.");

    public static AppError NotFound(Guid serverId) =>
        AppError.NotFound(Codes.NotFound, $"Server '{serverId}' was not found.");

    public static AppError NameTaken(string name) =>
        AppError.Conflict(Codes.NameTaken, $"A server named '{name}' already exists in this workspace.");

    public static AppError CredentialNameTaken(string name) =>
        AppError.Conflict(Codes.CredentialNameTaken, $"A credential named '{name}' already exists in this workspace.");

    public static AppError HostKeyMismatch(string presentedFingerprint) =>
        AppError.Conflict(Codes.HostKeyMismatch,
            $"The server presented host key {presentedFingerprint}, not the one you trusted. Test the connection again.");

    /// <summary>The SSH layer's message (no secrets): unreachable, timeout, authentication.</summary>
    public static AppError ConnectionFailed(string reason) =>
        AppError.WithStatus(BadGateway, Codes.ConnectionFailed, reason);

    public static AppError UnsupportedOs(string os) =>
        AppError.BadRequest(Codes.UnsupportedOs, $"'{os}' is not supported: TimeOps manages Linux servers.");

    public static AppError InvalidKey(string message)
    {
        var error = AppError.Validation(new ValidationResult([new ValidationFailure(PrivateKeyField, message)]));
        return AppError.WithDetails(BadRequest, Codes.InvalidKey, message, error.Details!);
    }
}
