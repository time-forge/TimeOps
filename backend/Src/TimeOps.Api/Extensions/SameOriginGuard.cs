namespace TimeOps.Api.Extensions;

/// <summary>
/// CSRF guard. The session cookie is SameSite=Strict, but "site" ignores ports and sub-domains: a page on
/// <c>http://localhost:3000</c> or an app TimeOps deployed on <c>app.example.com</c> is same-site and would carry the
/// cookie. Browsers label every request with <c>Sec-Fetch-Site</c>; unsafe methods are only accepted from the same
/// origin. Requests without the header (CLI, tests, old browsers) are not browser cross-origin requests and pass.
/// <para>
/// Hubs (<c>/hubs/*</c>) are checked for every method: a WebSocket handshake, server-sent events and long polling are
/// <c>GET</c> requests that carry the cookie, and <c>/hubs/terminal</c> is a shell on a server (docs/security.md
/// SEC-01). Without <c>Sec-Fetch-Site</c> a hub request is checked by its <c>Origin</c> against its <c>Host</c>;
/// with neither header it is not a browser cross-origin request and passes (it still needs the session).
/// <c>Sec-Fetch-Site</c> goes first because the browser computes it against the URL it called: through the Vite dev
/// proxy (<c>changeOrigin</c> rewrites <c>Host</c>, not <c>Origin</c>) the page and the hub stay same-origin.
/// </para>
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
            var request = context.Request;
            var method = request.Method;
            var unsafeMethod = !(HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method));
            var hub = request.Path.StartsWithSegments(ApiRoutes.HubsPrefix);

            if ((unsafeMethod || hub) && !IsSameOrigin(request, checkOrigin: hub))
            {
                // Status only: the status-code middleware writes the error envelope (FORBIDDEN).
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            await next(context);
        });
        return app;
    }

    /// <summary>
    /// False when the browser says another site or origin started the request. <paramref name="checkOrigin"/>: without
    /// <c>Sec-Fetch-Site</c>, compare <c>Origin</c> (when sent) with <c>Host</c>.
    /// </summary>
    private static bool IsSameOrigin(HttpRequest request, bool checkOrigin)
    {
        var site = request.Headers[FetchSiteHeader].ToString();
        if (site.Length > 0) return site is SameOrigin or UserInitiated;
        if (!checkOrigin) return true;

        var origin = request.Headers.Origin.ToString();
        if (origin.Length == 0) return true;
        // "null" (sandboxed frames, file: pages) and anything else that is not an absolute URL never matches.
        return Uri.TryCreate(origin, UriKind.Absolute, out var uri) && MatchesHost(uri, request.Host);
    }

    /// <summary>
    /// Host and port only: behind a TLS proxy the Api sees http while the page is https, so the scheme is not compared.
    /// A <c>Host</c> without a port matches an origin on its scheme's default port.
    /// </summary>
    private static bool MatchesHost(Uri origin, HostString host) =>
        string.Equals(origin.Host, host.Host, StringComparison.OrdinalIgnoreCase)
        && (host.Port is { } port ? origin.Port == port : origin.IsDefaultPort);
}
