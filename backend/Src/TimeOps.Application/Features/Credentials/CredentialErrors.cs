using TimeOps.Application.Common;

namespace TimeOps.Application.Features.Credentials;

public static class CredentialErrors
{
    public static class Codes
    {
        public const string NotFound = "CREDENTIAL_NOT_FOUND";
        public const string NameTaken = "CREDENTIAL_NAME_TAKEN";
        public const string InUse = "CREDENTIAL_IN_USE";
        public const string KindNotSupported = "CREDENTIAL_KIND_NOT_SUPPORTED";
        public const string InvalidKey = "CREDENTIAL_INVALID_KEY";
        public const string WorkspaceKey = "CREDENTIAL_WORKSPACE_KEY";
        public const string SecretRequired = "CREDENTIAL_SECRET_REQUIRED";
        public const string UsernameRequired = "CREDENTIAL_USERNAME_REQUIRED";
    }

    public static AppError NotFound(Guid credentialId) =>
        AppError.NotFound(Codes.NotFound, $"Credential '{credentialId}' was not found.");

    public static AppError NameTaken(string name) =>
        AppError.Conflict(Codes.NameTaken, $"A credential named '{name}' already exists in this workspace.");

    public static AppError InUse(string name, IEnumerable<string> users) =>
        AppError.Conflict(Codes.InUse, $"Credential '{name}' is used by {string.Join(", ", users)}. Pick another credential there first.");

    public static AppError KindNotSupported(string kind, string where, IEnumerable<string> allowed) =>
        AppError.BadRequest(Codes.KindNotSupported, $"A {kind} credential cannot be used for {where}; use {string.Join(" or ", allowed)}.");

    public static AppError InvalidKey(string reason) =>
        AppError.BadRequest(Codes.InvalidKey, $"The private key cannot be read: {reason}");

    public static AppError WorkspaceKey =>
        AppError.Conflict(Codes.WorkspaceKey, "The TimeOps key is managed by TimeOps: it cannot be edited or deleted.");

    public static AppError SecretRequired(string field) =>
        AppError.BadRequest(Codes.SecretRequired, $"This kind of credential needs a {field}.");

    public static AppError UsernameRequired =>
        AppError.BadRequest(Codes.UsernameRequired, "A username and password credential needs a username.");
}
