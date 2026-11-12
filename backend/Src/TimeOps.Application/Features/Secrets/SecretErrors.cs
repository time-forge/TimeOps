using TimeOps.Application.Common;

namespace TimeOps.Application.Features.Secrets;

public static class SecretErrors
{
    public static class Codes
    {
        public const string NotFound = "SECRET_NOT_FOUND";
        public const string NameTaken = "SECRET_NAME_TAKEN";
        public const string InUse = "SECRET_IN_USE";
    }

    public static AppError NotFound(Guid secretId) =>
        AppError.NotFound(Codes.NotFound, $"Secret '{secretId}' was not found.");

    public static AppError NameTaken(string name, string group) =>
        AppError.Conflict(Codes.NameTaken, $"A secret named '{name}' already exists in group '{group}'.");

    public static AppError InUse(string name, IEnumerable<string> apps) =>
        AppError.Conflict(Codes.InUse, $"Secret '{name}' is used by {string.Join(", ", apps)}. Remove the references first.");
}
