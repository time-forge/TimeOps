namespace TimeOps.Application.Common;

/// <summary>Errors shared by every feature and by the Api's error handling.</summary>
public static class CommonErrors
{
    /// <summary>Stable error codes (part of the Api contract). Never change a value once released.</summary>
    public static class Codes
    {
        public const string ValidationFailed = "VALIDATION_FAILED";
        public const string BadRequest = "BAD_REQUEST";
        public const string Unauthorized = "UNAUTHORIZED";
        public const string Forbidden = "FORBIDDEN";
        public const string NotFound = "NOT_FOUND";
        public const string MethodNotAllowed = "METHOD_NOT_ALLOWED";
        public const string PayloadTooLarge = "PAYLOAD_TOO_LARGE";
        public const string UnsupportedMediaType = "UNSUPPORTED_MEDIA_TYPE";
        public const string HttpError = "HTTP_ERROR";
        public const string ConcurrencyConflict = "CONCURRENCY_CONFLICT";
        public const string InternalError = "INTERNAL_ERROR";
    }

    internal const string ValidationFailedMessage = "The request is invalid.";

    public static AppError ConcurrencyConflict =>
        AppError.Conflict(Codes.ConcurrencyConflict, "The data was changed by another request. Reload and try again.");

    /// <summary>Unexpected failures: the real cause only goes to the log.</summary>
    public static AppError Internal =>
        AppError.Internal(Codes.InternalError, "An unexpected error occurred.");

    /// <summary>Request problems detected by the framework (malformed body, unknown route, wrong method, ...).</summary>
    public static AppError ForStatus(int statusCode, string message) =>
        AppError.WithStatus(statusCode, CodeForStatus(statusCode), message);

    private static string CodeForStatus(int statusCode) => statusCode switch
    {
        400 => Codes.BadRequest,
        401 => Codes.Unauthorized,
        403 => Codes.Forbidden,
        404 => Codes.NotFound,
        405 => Codes.MethodNotAllowed,
        413 => Codes.PayloadTooLarge,
        415 => Codes.UnsupportedMediaType,
        _ => Codes.HttpError,
    };
}
