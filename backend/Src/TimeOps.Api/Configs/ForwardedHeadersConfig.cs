using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;
using IPNetwork = System.Net.IPNetwork; // not the obsolete one of HttpOverrides

namespace TimeOps.Api.Configs;

/// <summary>Host configuration: which proxies may say who the client is (docs/releases.md "Behind a proxy").</summary>
public sealed class ProxyTrustOptions
{
    public const string SectionName = "Network";
    public const string TrustedProxiesSetting = SectionName + ":" + nameof(TrustedProxies);

    private const char Separator = ',';

    /// <summary>
    /// Networks of the proxies in front of the Api, in CIDR notation, separated by commas (<c>172.20.0.0/16</c>; one
    /// address is <c>/32</c> or <c>/128</c>). Empty: no proxy, forwarded headers are ignored.
    /// </summary>
    public string TrustedProxies { get; set; } = "";

    /// <summary>The networks; false when an entry is not a network or is every address (<c>/0</c>).</summary>
    public bool TryGetNetworks(out IReadOnlyList<IPNetwork> networks)
    {
        var parsed = new List<IPNetwork>();
        networks = parsed;
        foreach (var entry in TrustedProxies.Split(Separator, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!IPNetwork.TryParse(entry, out var network) || network.PrefixLength == 0) return false;
            parsed.Add(network);
        }
        return true;
    }
}

/// <summary>
/// Client address and scheme behind a proxy (docs/security.md SEC-10). <c>X-Forwarded-For</c> and
/// <c>X-Forwarded-Proto</c> are read only from a peer in <see cref="ProxyTrustOptions.TrustedProxies"/>: anyone else could
/// write them to get around limits per address or to change the <c>Secure</c> flag of the session cookie.
/// </summary>
internal static class ForwardedHeadersConfig
{
    private const string InvalidMessage =
        ProxyTrustOptions.TrustedProxiesSetting + " is invalid: networks in CIDR notation separated by commas, for example 172.20.0.0/16"
        + " (one address: 172.20.0.3/32); /0 is refused because it trusts everyone.";

    /// <summary>The setting of <c>ASPNETCORE_FORWARDEDHEADERS_ENABLED</c>; on its own it no longer has an effect.</summary>
    private const string FrameworkSwitch = "FORWARDEDHEADERS_ENABLED";

    public static IServiceCollection AddTimeOpsForwardedHeaders(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ProxyTrustOptions>()
            .Bind(configuration.GetSection(ProxyTrustOptions.SectionName))
            .Validate(options => options.TryGetNetworks(out _), InvalidMessage)
            .ValidateOnStart();

        // PostConfigure: also wins over ASPNETCORE_FORWARDEDHEADERS_ENABLED (older installs set it), which trusts everyone.
        services.AddOptions<ForwardedHeadersOptions>().PostConfigure<IOptions<ProxyTrustOptions>, ILogger<ProxyTrustOptions>>((options, trust, logger) =>
        {
            trust.Value.TryGetNetworks(out var networks);
            if (networks.Count == 0 && configuration.GetValue<bool>(FrameworkSwitch))
                logger.LogWarning("ASPNETCORE_FORWARDEDHEADERS_ENABLED has no effect without {Setting}: behind a proxy, set it to the"
                    + " proxy's network, or the session cookie is not marked Secure", ProxyTrustOptions.TrustedProxiesSetting);
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            foreach (var network in networks) options.KnownIPNetworks.Add(network);
            // The middleware reads two empty lists as "trust every peer", so without a proxy the headers are switched off.
            options.ForwardedHeaders = networks.Count == 0
                ? ForwardedHeaders.None
                : ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            // Walk back through every trusted proxy (CDN → proxy → Api); it stops at the first address not trusted.
            options.ForwardLimit = null;
        });
        return services;
    }
}
