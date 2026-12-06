using TimeOps.Application.Common;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.DomainNames;

/// <summary>Errors of domains (Docker applications now; clusters later).</summary>
public static class DomainErrors
{
    public static class Codes
    {
        public const string NotFound = "DOMAIN_NOT_FOUND";
        public const string Invalid = "DOMAIN_INVALID";
        public const string Taken = "DOMAIN_TAKEN";
        public const string ServiceUnknown = "DOMAIN_SERVICE_UNKNOWN";
        public const string RedirectInvalid = "DOMAIN_REDIRECT_INVALID";
        public const string Limit = "DOMAIN_LIMIT";
        public const string ProxyApp = "DOMAIN_PROXY_APP";
        public const string NoPublicAddress = "DOMAIN_NO_PUBLIC_ADDRESS";
    }

    private const int BadRequest = 400;
    private const string HostnameField = "hostname";

    public static AppError NotFound(Guid domainId) =>
        AppError.NotFound(Codes.NotFound, $"Domain '{domainId}' was not found on this application.");

    /// <summary>The hostname is refused; <c>details["hostname"]</c> says why.</summary>
    public static AppError Invalid(string problem) =>
        AppError.WithDetails(BadRequest, Codes.Invalid, $"The hostname {problem}.",
            new Dictionary<string, string[]> { [HostnameField] = [$"The hostname {problem}."] });

    public static AppError Taken(string hostname, string path, string app) =>
        AppError.Conflict(Codes.Taken, $"{hostname}{(path == DockerAppDomain.RootPath ? "" : path)} is already routed to application '{app}' on this Docker host.");

    public static AppError ServiceUnknown(string service, IEnumerable<string> services) =>
        AppError.BadRequest(Codes.ServiceUnknown, $"The compose file has no service '{service}'. Services: {string.Join(", ", services)}.");

    public static AppError RedirectInvalid(string reason) => AppError.BadRequest(Codes.RedirectInvalid, reason);

    public const string RedirectUnknownReason = "The redirect target is not a domain of this application.";
    public const string RedirectChainReason = "The redirect target redirects itself: point to the domain that serves the application.";
    public const string RedirectTargetedReason = "Other domains redirect to this one: change them first.";

    public static AppError Limit(int max) =>
        AppError.Conflict(Codes.Limit, $"An application has at most {max} domains.");

    public static AppError ProxyApp(string name) =>
        AppError.BadRequest(Codes.ProxyApp, $"'{name}' is the Docker host's proxy: it has no domains of its own.");

    public static AppError NoPublicAddress(string host) =>
        AppError.BadRequest(Codes.NoPublicAddress,
            $"Docker host '{host}' has no public IPv4 address: detect or enter it on the Docker host's proxy card first.");

    /// <summary>Not an error: the warning a domain response carries when the hostname is also used on another Docker host.</summary>
    public static string UsedElsewhereWarning(IEnumerable<string> apps) =>
        $"Also used by {string.Join(", ", apps)} on another Docker host: DNS can point to one place only.";
}
