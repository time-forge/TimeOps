using System.Diagnostics;
using FluentResults;
using TimeOps.Application.Common;

namespace TimeOps.Api;

public record ApiResponse<T>(bool Success, string TraceId, T Data);

public record ApiErrorResponse(bool Success, string TraceId, ApiError Error);

public record ApiError(string Code, string Message, IDictionary<string, string[]>? Details = null);

/// <summary>Maps service results to the response envelope (docs/ui.md, frontend src/@types/common.ts).</summary>
public static class ApiResults
{
    /// <summary>
    /// W3C trace id of the request: the same id as in logs and OpenTelemetry traces, so a traceId reported by the UI
    /// can be found in every log line of that request. Falls back to Kestrel's id when no Activity exists.
    /// </summary>
    public static string TraceId(HttpContext context) =>
        Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;

    public static IResult Ok<T>(HttpContext context, T data) =>
        Results.Ok(new ApiResponse<T>(true, TraceId(context), data));

    public static IResult Error(HttpContext context, AppError error) =>
        Results.Json(
            new ApiErrorResponse(false, TraceId(context), new ApiError(error.Code, error.Message, error.Details)),
            statusCode: error.StatusCode);

    public static IResult FromResult<T>(HttpContext context, Result<T> result) =>
        result.IsFailed ? FromErrors(context, result.Errors) : Ok(context, result.Value);

    public static IResult FromResult(HttpContext context, Result result) =>
        result.IsFailed ? FromErrors(context, result.Errors) : Results.NoContent();

    /// <summary>
    /// Services only return <see cref="AppError"/>. Any other error (e.g. <c>Result.Fail("text")</c>) breaks the
    /// error standard and is answered as a 500, so it shows up instead of leaking an unknown shape.
    /// </summary>
    private static IResult FromErrors(HttpContext context, IReadOnlyList<IError> errors) =>
        Error(context, errors.FirstOrDefault() as AppError ?? CommonErrors.Internal);
}
