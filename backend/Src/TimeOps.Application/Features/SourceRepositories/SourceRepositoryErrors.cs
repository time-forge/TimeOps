using TimeOps.Application.Common;

namespace TimeOps.Application.Features.SourceRepositories;

public static class SourceRepositoryErrors
{
    public static class Codes
    {
        public const string NotFound = "SOURCE_REPOSITORY_NOT_FOUND";
        public const string NameTaken = "SOURCE_REPOSITORY_NAME_TAKEN";
        public const string UrlTaken = "SOURCE_REPOSITORY_URL_TAKEN";
        public const string UrlInvalid = "SOURCE_REPOSITORY_URL_INVALID";
        /// <summary>No longer returned (repositories pick a credential); kept because released codes never change.</summary>
        public const string TokenRequired = "SOURCE_REPOSITORY_TOKEN_REQUIRED";
        public const string InUse = "SOURCE_REPOSITORY_IN_USE";
    }

    public static AppError InUse(string name, IEnumerable<string> apps) =>
        AppError.Conflict(Codes.InUse, $"Repository '{name}' is the source of {string.Join(", ", apps)}. Change or delete those applications first.");

    public static AppError NotFound(Guid repositoryId) =>
        AppError.NotFound(Codes.NotFound, $"Repository '{repositoryId}' was not found.");

    public static AppError NameTaken(string name) =>
        AppError.Conflict(Codes.NameTaken, $"A repository named '{name}' already exists in this workspace.");

    public static AppError UrlTaken(string url) =>
        AppError.Conflict(Codes.UrlTaken, $"Repository '{url}' is already connected in this workspace.");

    public static AppError UrlInvalid(string reason) =>
        AppError.BadRequest(Codes.UrlInvalid, reason);

    public static AppError TokenRequired =>
        AppError.BadRequest(Codes.TokenRequired, "Token authentication needs a token.");
}
