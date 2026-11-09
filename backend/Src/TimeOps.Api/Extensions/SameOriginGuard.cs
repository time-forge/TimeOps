namespace TimeOps.Api.Extensions;

/// <summary>
/// CSRF guard. The session cookie is SameSite=Strict, but "site" ignores ports and sub-domains: a page on
/// <c>http://localhost:3000</c> or an app TimeOps deployed on <c>app.example.com</c> is same-site and would carry the
/// cookie. Browsers label every request with <c>Sec-Fetch-Site</c>; unsafe methods are only accepted from the same
/// origin. Requests without the header (CLI, tests, old browsers) are not browser cross-origin requests and pass.
/// </summary>
internal static class SameOriginGuard
{
    public const string FetchSiteHeader = "Sec-Fetch-Site";
    public const string SameOrigin = "same-origin";

    /// <summary>The user typed the URL or used a bookmark: no other page initiated it.</summary>
    public const string UserInitiated = "none";

    public static WebApplication UseSameOriginGuard(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            var method = context.Request.Method;
            var unsafeMethod = !(HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method));
            var site = context.Request.Headers[FetchSiteHeader].ToString();

            if (unsafeMethod && site.Length > 0 && site != SameOrigin && site != UserInitiated)
            {
                // Status only: the status-code middleware writes the error envelope (FORBIDDEN).
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            await next(context);
        });
        return app;
    }
}
