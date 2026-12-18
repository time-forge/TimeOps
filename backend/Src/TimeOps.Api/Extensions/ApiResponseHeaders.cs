using Microsoft.Net.Http.Headers;
using TimeOps.Mcp;

namespace TimeOps.Api.Extensions;

/// <summary>
/// Headers on every API response (docs/security.md SEC-54, spec 2026-12-18-xss-design): <c>X-Content-Type-Options:
/// nosniff</c>, so a browser never reads a response as another type than the one declared, and <c>Cache-Control:
/// no-store</c> unless the endpoint set its own, so names, audit entries and revealed values never stay in the browser's
/// disk cache. Set when the headers are sent (<c>OnStarting</c>), so error envelopes, 401 / 403 from the middleware
/// after it and file downloads get them too. The UI's own headers are <see cref="WebUi"/>'s.
/// </summary>
internal static class ApiResponseHeaders
{
    public const string NoSniff = "nosniff";
    public const string NoStore = "no-store";

    // The hubs (negotiate) and MCP answer with workspace data too.
    private static readonly PathString[] Prefixes = [ApiRoutes.ApiPrefix, ApiRoutes.HubsPrefix, ApiRoutes.OpenApiPrefix, McpSetup.Route];

    public static WebApplication UseApiResponseHeaders(this WebApplication app)
    {
        app.Use((context, next) =>
        {
            if (Prefixes.Any(p => context.Request.Path.StartsWithSegments(p)))
            {
                context.Response.OnStarting(static state =>
                {
                    var headers = ((HttpResponse)state).Headers;
                    headers[HeaderNames.XContentTypeOptions] = NoSniff;
                    if (string.IsNullOrEmpty(headers.CacheControl)) headers.CacheControl = NoStore;
                    return Task.CompletedTask;
                }, context.Response);
            }
            return next(context);
        });
        return app;
    }
}
