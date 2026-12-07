using System.Globalization;
using TimeOps.Application.Features.Docker;
using YamlDotNet.Serialization;

namespace TimeOps.Infra.DomainNames;

/// <summary>
/// Traefik dynamic configuration (file provider) from <see cref="ProxyRoute"/> records. Built as objects and serialized
/// with YamlDotNet, never by text templates: hostnames are <c>Hostname</c> values and paths are validated, so neither can
/// add keys or break a rule.
/// </summary>
public sealed class TraefikRouteRenderer : IProxyRouteRenderer
{
    private const string Http = "http";
    private const string Routers = "routers";
    private const string Services = "services";
    private const string Middlewares = "middlewares";
    private const string Rule = "rule";
    private const string EntryPoints = "entryPoints";
    private const string Service = "service";
    private const string Tls = "tls";
    private const string CertResolver = "certResolver";
    private const string LoadBalancer = "loadBalancer";
    private const string Servers = "servers";
    private const string Url = "url";
    private const string StripPrefix = "stripPrefix";
    private const string Prefixes = "prefixes";
    private const string RedirectRegex = "redirectRegex";
    private const string RedirectScheme = "redirectScheme";
    private const string Regex = "regex";
    private const string Replacement = "replacement";
    private const string Permanent = "permanent";
    private const string Scheme = "scheme";
    private const string Https = "https";
    private const string Headers = "headers";
    private const string StsSeconds = "stsSeconds";
    private const string HstsSuffix = "-hsts";
    /// <summary>One year: long enough to matter, short enough to recover from. No includeSubDomains, no preload.</summary>
    public const int HstsMaxAgeSeconds = 31_536_000;
    /// <summary>Traefik's built-in service for routers that only redirect.</summary>
    private const string NoopService = "noop@internal";
    private const string HttpSuffix = "-http";
    private const string StripSuffix = "-strip";
    private const string RedirectSuffix = "-redirect";
    private const string AnyUrl = "^https?://[^/]+(.*)$";
    private const string HostRule = "Host(`{0}`)";
    private const string PathRule = " && PathPrefix(`{0}`)";
    private const string RootPath = "/";
    private const string HeaderComment = "# Written by TimeOps (route sync). Do not edit: the next sync rewrites it.\n";

    private static readonly ISerializer Yaml = new SerializerBuilder().DisableAliases().Build();

    public string RenderApp(string project, IReadOnlyList<ProxyRoute> routes)
    {
        var routers = new Dictionary<string, object>(StringComparer.Ordinal);
        var services = new Dictionary<string, object>(StringComparer.Ordinal);
        var middlewares = new Dictionary<string, object>(StringComparer.Ordinal);
        for (var i = 0; i < routes.Count; i++)
        {
            var route = routes[i];
            var name = string.Create(CultureInfo.InvariantCulture, $"{project}-{i}");
            var rule = string.Format(CultureInfo.InvariantCulture, HostRule, route.Host.Value)
                       + (route.Path == RootPath ? "" : string.Format(CultureInfo.InvariantCulture, PathRule, route.Path));
            var own = new List<string>();
            string service;
            if (route.RedirectTo is { } target)
            {
                var scheme = route.CertResolver is null ? Http : Https;
                middlewares[name + RedirectSuffix] = Map(RedirectRegex, new Dictionary<string, object>
                {
                    [Regex] = AnyUrl,
                    [Replacement] = $"{scheme}://{target.Value}${{1}}",
                    [Permanent] = true,
                });
                own.Add(name + RedirectSuffix);
                service = NoopService;
            }
            else
            {
                if (route.StripPath) middlewares[name + StripSuffix] = Map(StripPrefix, Map(Prefixes, new List<string> { route.Path }));
                if (route.StripPath) own.Add(name + StripSuffix);
                services[name] = Map(LoadBalancer, Map(Servers, route.Upstreams.Select(u => Map(Url, u)).ToList()));
                service = name;
            }

            if (route.CertResolver is { } resolver)
            {
                routers[name + HttpSuffix] = Router(rule, Http, [DockerProxy.HttpsRedirectMiddleware], service);
                // Defined in this file (not the shared one): a proxy whose shared file predates it still finds it.
                if (route.Hsts) middlewares[name + HstsSuffix] = Map(Headers, Map(StsSeconds, HstsMaxAgeSeconds));
                var secure = Router(rule, Https, route.Hsts ? [.. own, name + HstsSuffix] : own, service);
                secure[Tls] = Map(CertResolver, resolver);
                routers[name] = secure;
            }
            else
            {
                routers[name] = Router(rule, Http, own, service);
            }
        }

        var http = new Dictionary<string, object>(StringComparer.Ordinal) { [Routers] = routers };
        if (middlewares.Count > 0) http[Middlewares] = middlewares;
        if (services.Count > 0) http[Services] = services;
        return HeaderComment + Yaml.Serialize(Map(Http, http));
    }

    /// <summary>
    /// The shared middleware. No catch-all router is written: a request for an unknown hostname matches no router, so
    /// Traefik answers 404 with its default certificate and never asks Let's Encrypt for it.
    /// </summary>
    public string RenderShared() =>
        HeaderComment + Yaml.Serialize(Map(Http, Map(Middlewares, Map(DockerProxy.HttpsRedirectMiddleware,
            Map(RedirectScheme, new Dictionary<string, object> { [Scheme] = Https, [Permanent] = true })))));

    private static Dictionary<string, object> Router(string rule, string entryPoint, IReadOnlyList<string> middlewares, string service)
    {
        var router = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            [Rule] = rule,
            [EntryPoints] = new List<string> { entryPoint },
        };
        if (middlewares.Count > 0) router[Middlewares] = middlewares.ToList();
        router[Service] = service;
        return router;
    }

    private static Dictionary<string, object> Map(string key, object value) => new(StringComparer.Ordinal) { [key] = value };
}
