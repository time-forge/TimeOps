using System.Net;

namespace TimeOps.Application.Features.Settings;

/// <summary>Domains: DNS checks and the proxy route sync (read through <see cref="ISettingsService.GetDomains"/>).</summary>
/// <param name="Resolvers">Public DNS servers asked in order (never the machine's own cache).</param>
/// <param name="DnsBudget">Time for one hostname's check, all resolvers together.</param>
/// <param name="RouteSyncInterval">The route sync worker's sweep for pending domains (it also wakes on every save).</param>
public sealed record DomainSettings(IReadOnlyList<string> Resolvers, TimeSpan DnsBudget, TimeSpan RouteSyncInterval);

/// <summary>The <c>Domains</c> section; the defaults apply when it is absent. Validated at start.</summary>
public sealed class DomainsOptions
{
    public const string SectionName = "Domains";
    public const int DefaultDnsTimeoutSeconds = 5;
    public const int DefaultRouteSyncIntervalSeconds = 30;
    public static readonly IReadOnlyList<string> DefaultResolvers = ["1.1.1.1", "8.8.8.8"];

    /// <summary>Null or empty = <see cref="DefaultResolvers"/>.</summary>
    public List<string>? Resolvers { get; set; }

    public int DnsTimeoutSeconds { get; set; } = DefaultDnsTimeoutSeconds;

    public int RouteSyncIntervalSeconds { get; set; } = DefaultRouteSyncIntervalSeconds;

    public IReadOnlyList<string> EffectiveResolvers => Resolvers is { Count: > 0 } list ? list : DefaultResolvers;

    public bool IsValid() =>
        EffectiveResolvers.All(r => IPAddress.TryParse(r, out _))
        && DnsTimeoutSeconds is >= 1 and <= 30
        && RouteSyncIntervalSeconds is >= 5 and <= 3600;
}
