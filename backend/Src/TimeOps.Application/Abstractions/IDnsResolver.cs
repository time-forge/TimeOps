namespace TimeOps.Application.Abstractions;

/// <summary>A and AAAA answers for a hostname from one public resolver.</summary>
/// <param name="Answered">A resolver answered (an empty answer is "no records"); false = none reachable in time.</param>
public sealed record DnsAnswer(IReadOnlyList<string> A, IReadOnlyList<string> Aaaa, bool Answered);

/// <summary>
/// Resolves hostnames through given DNS servers (public resolvers, never the machine's cache: it may lie about records
/// just changed). Infra: <c>DnsClientResolver</c>.
/// </summary>
public interface IDnsResolver
{
    /// <summary>Asks each server in order until one answers, within <paramref name="budget"/> in all; never throws for DNS failures.</summary>
    Task<DnsAnswer> ResolveAsync(string hostname, IReadOnlyList<string> servers, TimeSpan budget, CancellationToken ct);
}
