using FluentResults;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.DomainNames;
using TimeOps.Contracts.Docker;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.DomainNames;

/// <summary>DNS and certificate rechecks and the records to create for a Docker application's domains (no audit: checks change no configuration).</summary>
public sealed class DomainCheckService(
    IDockerAppRepository apps,
    IDockerHostRepository hosts,
    IDomainDnsChecker dns,
    IDnsRecordSuggester suggester,
    IDockerAppDomainService domains,
    IDockerCertificateCheck certificates,
    TimeProvider time) : IDomainCheckService
{
    public const string NoAddressHint = "The Docker host's public IPv4 is unknown: detect it on the Docker host's proxy card, then come back.";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<DockerDomainListResponse>> CheckAppAsync(Guid workspaceId, Guid appId, CancellationToken ct)
    {
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return DockerAppErrors.NotFound(appId);
        var expected = await ExpectedAsync(app, ct);
        foreach (var domain in app.Domains) await CheckAsync(domain, expected, ct);
        await certificates.RecordAsync(workspaceId, app.DockerHostId, [.. app.Domains], ct);
        await apps.SaveChangesAsync(ct);
        return await domains.ListAsync(workspaceId, appId, ct);
    }

    public async Task<Result<DockerDomainResponse>> CheckDomainAsync(Guid workspaceId, Guid appId, Guid domainId, CancellationToken ct)
    {
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return DockerAppErrors.NotFound(appId);
        var domain = app.Domains.FirstOrDefault(d => d.Id == domainId);
        if (domain is null) return DomainErrors.NotFound(domainId);
        await CheckAsync(domain, await ExpectedAsync(app, ct), ct);
        await certificates.RecordAsync(workspaceId, app.DockerHostId, [domain], ct);
        await apps.SaveChangesAsync(ct);
        return domain.ToResponse(Now);
    }

    public async Task<Result<DnsEntriesResponse>> DnsEntriesAsync(Guid workspaceId, Guid appId, CancellationToken ct)
    {
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return DockerAppErrors.NotFound(appId);
        var expected = await ExpectedAsync(app, ct);
        var records = suggester.Suggest(app.Domains.Select(d => (Hostname.Parse(d.Hostname), d.DnsStatus)), expected);
        return new DnsEntriesResponse([.. records.Select(r => new DnsRecordResponse(r.Type, r.Name, r.Value))], suggester.ToBind(records),
            expected.Ipv4 is null ? NoAddressHint : null);
    }

    private async Task CheckAsync(DockerAppDomain domain, PublicAddresses expected, CancellationToken ct)
    {
        var result = await dns.CheckAsync(Hostname.Parse(domain.Hostname), expected, ct);
        domain.RecordDns(result.Status, DockerDomainMappings.WriteAddresses(result.Addresses), Now);
    }

    private async Task<PublicAddresses> ExpectedAsync(DockerApp app, CancellationToken ct)
    {
        var host = await hosts.FindAsync(app.WorkspaceId, app.DockerHostId, ct);
        return new PublicAddresses(host?.PublicIpv4, host?.PublicIpv6);
    }
}
