using System.Text.Json;
using FluentResults;
using FluentValidation.Results;

namespace TimeOps.Application.Common;

/// <summary>
/// The only error type services return. Carries the HTTP status, a stable machine-readable code (UPPER_SNAKE_CASE,
/// declared as a constant in an <c>XxxErrors.Codes</c> class) and a human-readable message. Clients branch on
/// <see cref="Code"/>, never on <see cref="Error.Message"/>. Standard: .claude/rules/backend.md "Errors".
/// </summary>
/// <remarks>
/// Never create one at a call site. Declare it once in the feature's error catalog (<c>WorkspaceErrors</c>) and
/// return it: <c>return WorkspaceErrors.LastWorkspace;</c> (FluentResults converts an <c>Error</c> to a <c>Result</c>).
/// </remarks>
public sealed class AppError : Error
{
    private AppError(int statusCode, string code, string message, IDictionary<string, string[]>? details = null)
        : base(message)
    {
        StatusCode = statusCode;
        Code = code;
        Details = details;
    }

    public int StatusCode { get; }

    public string Code { get; }

    /// <summary>Field errors (camelCase field name → messages); only for validation errors.</summary>
    public IDictionary<string, string[]>? Details { get; }

    // Status codes are plain ints: Application does not reference ASP.NET.
    public static AppError BadRequest(string code, string message) => new(400, code, message);

    public static AppError Forbidden(string code, string message) => new(403, code, message);

    public static AppError NotFound(string code, string message) => new(404, code, message);

    public static AppError Conflict(string code, string message) => new(409, code, message);

    public static AppError Internal(string code, string message) => new(500, code, message);

    /// <summary>Any other status (e.g. 502 when an upstream server fails). Prefer the named factories.</summary>
    public static AppError WithStatus(int statusCode, string code, string message) => new(statusCode, code, message);

    /// <summary>An error with field details under its own code (e.g. an unreadable SSH key on <c>auth.privateKey</c>).</summary>
    public static AppError WithDetails(int statusCode, string code, string message, IDictionary<string, string[]> details) =>
        new(statusCode, code, message, details);

    /// <summary>400 <c>VALIDATION_FAILED</c> with field errors in <see cref="Details"/>.</summary>
    public static AppError Validation(ValidationResult validation)
    {
        // camelCase keys, like every other JSON field of the Api ("Name" → "name", "Auth.Password" → "auth.password").
        var details = validation.Errors
            .GroupBy(failure => string.Join('.', failure.PropertyName.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName)))
            .ToDictionary(group => group.Key, group => group.Select(failure => failure.ErrorMessage).ToArray());

        return new AppError(400, CommonErrors.Codes.ValidationFailed, CommonErrors.ValidationFailedMessage, details);
    }
}
