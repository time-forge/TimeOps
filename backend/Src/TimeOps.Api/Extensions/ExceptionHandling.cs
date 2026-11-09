using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using TimeOps.Application.Common;

namespace TimeOps.Api.Extensions;

/// <summary>
/// Global exception handler: maps exceptions to an <see cref="AppError"/> and writes the standard envelope.
/// Expected failures never get here (services return <c>Result</c> errors); this is for client mistakes the
/// framework detects (malformed JSON) and for real bugs.
/// </summary>
internal sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    /// <summary>Non-standard status used by nginx for "client closed request"; no body is written.</summary>
    private const int ClientClosedRequest = 499;

    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        // The client went away: nothing to answer and nothing to alert on.
        if (exception is OperationCanceledException && context.RequestAborted.IsCancellationRequested)
        {
            context.Response.StatusCode = ClientClosedRequest;
            return true;
        }

        var error = exception switch
        {
            // Body binding failures: malformed JSON, missing body, payload too large, ...
            BadHttpRequestException bad => CommonErrors.ForStatus(bad.StatusCode, bad.Message),
            DbUpdateConcurrencyException => CommonErrors.ConcurrencyConflict,
            _ => CommonErrors.Internal,
        };

        if (error.StatusCode >= StatusCodes.Status500InternalServerError)
            logger.LogError(exception, "Unhandled exception for {Method} {Path}", context.Request.Method, context.Request.Path);
        else
            logger.LogInformation("Request rejected with {Status} {Code}: {Message}", error.StatusCode, error.Code, exception.Message);

        await ApiResults.Error(context, error).ExecuteAsync(context);
        return true;
    }
}

internal static class ExceptionHandling
{
    public static IServiceCollection AddApiErrorHandling(this IServiceCollection services)
    {
        services.AddExceptionHandler<ApiExceptionHandler>();
        services.AddProblemDetails(); // required by UseExceptionHandler(); only a fallback, our handler always answers
        // Binding errors throw BadHttpRequestException in every environment (by default only in Development;
        // elsewhere the framework writes a bare 400). Either way they end up in the envelope.
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        return services;
    }

    public static WebApplication UseApiErrorHandling(this WebApplication app)
    {
        app.UseExceptionHandler();
        // Bare status responses (unknown route 404, 405, 415, ...) also get the envelope.
        app.UseStatusCodePages(async statusContext =>
        {
            var http = statusContext.HttpContext;
            var status = http.Response.StatusCode;
            await ApiResults.Error(http, CommonErrors.ForStatus(status, ReasonPhrases.GetReasonPhrase(status)))
                .ExecuteAsync(http);
        });
        return app;
    }
}
