using System.Reflection;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Net.Http.Headers;
using TimeOps.Mcp;

namespace TimeOps.Api.Extensions;

/// <summary>
/// The React UI, embedded in the Api assembly (<c>ui/</c>, from <c>frontend/dist</c>; see TimeOps.Api.csproj), so the
/// platform ships as one container. <c>GET</c>/<c>HEAD</c> outside <c>/api</c>, <c>/hubs</c>, <c>/openapi</c> and <c>/mcp</c> only:
/// a path naming a file is served or 404, any other path gets <c>index.html</c> so client routes survive a reload.
/// Hashed assets are cached for a year; the page itself is revalidated on every load. Mapped before authentication:
/// the UI is public (it shows the sign-in page), the data behind it is not.
/// </summary>
internal static class WebUi
{
    private const string EmbeddedRoot = "ui";
    private const string IndexFile = "/index.html";
    private const string AssetsPrefix = "/assets";
    private const string ImmutableCache = "public, max-age=31536000, immutable";
    private const string NoCache = "no-cache";
    private const string NoSniff = "nosniff";
    private const string ReferrerPolicyHeader = "Referrer-Policy";
    private const string NoReferrer = "no-referrer";
    private const string NotBuilt =
        "The TimeOps UI is not part of this build. Build frontend/ (pnpm build) before the Api, or use the Vite dev server.";

    /// <summary>
    /// Inline styles for the component library (popover positioning) and the editors, <c>data:</c> fonts and images
    /// the build inlines; scripts from this origin only (no inline script); connections to this origin only (API and
    /// SignalR WebSockets); no other site may frame the page.
    /// </summary>
    private const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; "
        + "font-src 'self' data:; connect-src 'self'; worker-src 'self' blob:; object-src 'none'; base-uri 'self'; "
        + "form-action 'self'; frame-ancestors 'none'";

    /// <summary>Only the UI's text files are compressed; API responses never are (secrets next to user input: BREACH).</summary>
    private static readonly string[] CompressedTypes =
        ["text/html", "text/css", "text/javascript", "application/javascript", "image/svg+xml", "application/json"];

    /// <summary>
    /// Paths the server answers itself. Every other GET is the UI: a new server route outside <c>/api</c> (a health or
    /// metrics endpoint) must be added here, or the UI's fallback answers it with <c>index.html</c>.
    /// </summary>
    private static readonly PathString[] ServerPrefixes = [ApiRoutes.ApiPrefix, ApiRoutes.HubsPrefix, ApiRoutes.OpenApiPrefix, McpSetup.Route, ApiRoutes.Liveness, ApiRoutes.Readiness];

    public static IServiceCollection AddWebUi(this IServiceCollection services) =>
        services.AddResponseCompression(compression =>
        {
            compression.Providers.Add<BrotliCompressionProvider>();
            compression.Providers.Add<GzipCompressionProvider>();
            compression.MimeTypes = CompressedTypes;
        });

    public static WebApplication UseWebUi(this WebApplication app)
    {
        var files = OpenFiles();
        app.MapWhen(IsUiRequest, ui =>
        {
            if (files is null)
            {
                ui.Run(context =>
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return context.Response.WriteAsync(NotBuilt);
                });
                return;
            }

            var options = new StaticFileOptions
            {
                FileProvider = files,
                ContentTypeProvider = new FileExtensionContentTypeProvider(),
                OnPrepareResponse = static file => AddHeaders(file.Context),
            };
            ui.UseResponseCompression();
            ui.UseStaticFiles(options);
            ui.Use((context, next) =>
            {
                // A file that does not exist is a 404; anything else is a client route of the single-page app.
                if (Path.HasExtension(context.Request.Path.Value))
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return Task.CompletedTask;
                }

                context.Request.Path = IndexFile;
                return next(context);
            });
            ui.UseStaticFiles(options);
        });
        return app;
    }

    /// <summary>The embedded build, or null when the Api was built without <c>frontend/dist</c>.</summary>
    private static IFileProvider? OpenFiles()
    {
        // The assembly's time stamp: changes with every build, so ETags change with the files.
        var assembly = Assembly.GetExecutingAssembly();
        var built = File.Exists(assembly.Location)
            ? new DateTimeOffset(File.GetLastWriteTimeUtc(assembly.Location), TimeSpan.Zero)
            : DateTimeOffset.UtcNow;
        try
        {
            var embedded = new ManifestEmbeddedFileProvider(assembly, EmbeddedRoot, built);
            return embedded.GetFileInfo(IndexFile).Exists ? embedded : null;
        }
        catch (InvalidOperationException)
        {
            return null; // built without frontend/dist: the manifest has no ui/ directory
        }
    }

    internal static bool IsUiRequest(HttpContext context)
    {
        var request = context.Request;
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
            return false;
        foreach (var prefix in ServerPrefixes)
        {
            if (request.Path.StartsWithSegments(prefix))
                return false;
        }

        return true;
    }

    private static void AddHeaders(HttpContext context)
    {
        var headers = context.Response.Headers;
        headers[HeaderNames.CacheControl] = context.Request.Path.StartsWithSegments(AssetsPrefix) ? ImmutableCache : NoCache;
        headers[HeaderNames.ContentSecurityPolicy] = ContentSecurityPolicy;
        headers[HeaderNames.XContentTypeOptions] = NoSniff;
        headers[ReferrerPolicyHeader] = NoReferrer;
    }
}
