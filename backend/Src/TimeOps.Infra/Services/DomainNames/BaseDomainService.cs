using System.Security.Cryptography;
using FluentResults;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.DomainNames;
using TimeOps.Application.Services;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.DomainNames;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using DomainDnsStatus = TimeOps.Domains.Entities.DomainDnsStatus;

namespace TimeOps.Infra.Services.DomainNames;

/// <summary>
/// Base domains of Docker hosts (spec 2026-12-07-base-domains-design). Never touches the host: a base domain is only
/// offered as a suffix; the domains made from it are ordinary application domains.
/// </summary>
public sealed class BaseDomainService(
    IBaseDomainRepository baseDomains,
    IDockerHostRepository hosts,
    IDomainDnsChecker dns,
    IDnsRecordSuggester suggester,
    IAuditService audit,
    IValidator<CreateBaseDomainRequest> validator,
    TimeProvider time) : IBaseDomainService
{
    public const string WildcardPrefix = "*.";
    /// <summary>The random label of the wildcard check: only a wildcard record answers for it.</summary>
    public const string CheckLabelPrefix = "timeops-check-";
    private const string CheckAlphabet = "abcdefghijklmnopqrstuvwxyz0123456789";
    private const int CheckLabelRandomLength = 8;
    private const string AuditTargetType = "BaseDomain";
    private const string HostDetail = "dockerHost";
    private const string DefaultDetail = "isDefault";
    private static readonly HashSet<DomainDnsStatus> Fine = [DomainDnsStatus.Ok, DomainDnsStatus.Proxied];

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<BaseDomainListResponse>> ListAsync(Guid workspaceId, Guid? dockerHostId, CancellationToken ct)
    {
        var list = await baseDomains.ListAsync(workspaceId, dockerHostId, ct);
        var hostById = (await hosts.ListAsync(workspaceId, ct)).ToDictionary(h => h.Id);
        return new BaseDomainListResponse(list.Where(b => b.DockerHostId is { } id && hostById.ContainsKey(id))
            .Select(b => ToResponse(b, hostById[b.DockerHostId!.Value])).ToList());
    }

    public async Task<Result<BaseDomainResponse>> CreateAsync(Guid workspaceId, CreateBaseDomainRequest request, string actor, CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var input = request.Name.Trim();
        if (input.StartsWith(WildcardPrefix, StringComparison.Ordinal)) input = input[WildcardPrefix.Length..]; // "*.apps.example.com" means the same
        if (!Hostname.TryParse(input, out var name, out var problem)) return BaseDomainErrors.Invalid(problem!);
        if (name.Value.Length > BaseDomain.NameMaxLength)
            return BaseDomainErrors.Invalid(BaseDomainErrors.TooLongProblem);
        if (name.IsSslip) return BaseDomainErrors.Invalid(BaseDomainErrors.SslipProblem);
        var host = await hosts.FindAsync(workspaceId, request.DockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(request.DockerHostId);
        if (await baseDomains.NameExistsAsync(workspaceId, host.Id, name.Value, ct)) return BaseDomainErrors.Taken(name.Value, host.Name);

        var siblings = await baseDomains.ListForHostTrackedAsync(workspaceId, host.Id, ct);
        var isDefault = siblings.Count == 0 || request.IsDefault == true;
        if (isDefault)
            foreach (var other in siblings) other.SetDefault(false, actor, Now);
        var baseDomain = new BaseDomain(workspaceId, host.Id, name, isDefault, actor, Now);
        await CheckDnsAsync(baseDomain, host, ct);
        await baseDomains.AddAsync(baseDomain, ct);
        // The unique (target, name) index decides a race between two creates.
        if (!await baseDomains.TrySaveAsync(ct)) return BaseDomainErrors.Taken(name.Value, host.Name);
        await audit.RecordAsync(Entry(baseDomain, host, AuditActions.BaseDomainCreate), ct);
        return ToResponse(baseDomain, host);
    }

    public async Task<Result<BaseDomainResponse>> UpdateAsync(Guid workspaceId, Guid id, UpdateBaseDomainRequest request, string actor,
        CancellationToken ct)
    {
        var baseDomain = await baseDomains.FindAsync(workspaceId, id, ct);
        if (baseDomain?.DockerHostId is not { } hostId) return BaseDomainErrors.NotFound(id);
        var host = await hosts.FindAsync(workspaceId, hostId, ct);
        if (host is null) return BaseDomainErrors.NotFound(id);
        if (request.IsDefault)
            foreach (var other in await baseDomains.ListForHostTrackedAsync(workspaceId, hostId, ct))
                other.SetDefault(other.Id == baseDomain.Id, actor, Now);
        else
            baseDomain.SetDefault(false, actor, Now);
        await baseDomains.SaveChangesAsync(ct);
        await audit.RecordAsync(Entry(baseDomain, host, AuditActions.BaseDomainUpdate), ct);
        return ToResponse(baseDomain, host);
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid id, string actor, CancellationToken ct)
    {
        var baseDomain = await baseDomains.FindAsync(workspaceId, id, ct);
        if (baseDomain?.DockerHostId is not { } hostId) return BaseDomainErrors.NotFound(id);
        var host = await hosts.FindAsync(workspaceId, hostId, ct);
        baseDomains.Delete(baseDomain);
        await baseDomains.SaveChangesAsync(ct);
        if (host is not null) await audit.RecordAsync(Entry(baseDomain, host, AuditActions.BaseDomainDelete), ct);
        return Result.Ok();
    }

    public async Task<Result<BaseDomainResponse>> CheckAsync(Guid workspaceId, Guid id, CancellationToken ct)
    {
        var baseDomain = await baseDomains.FindAsync(workspaceId, id, ct);
        if (baseDomain?.DockerHostId is not { } hostId) return BaseDomainErrors.NotFound(id);
        var host = await hosts.FindAsync(workspaceId, hostId, ct);
        if (host is null) return BaseDomainErrors.NotFound(id);
        await CheckDnsAsync(baseDomain, host, ct);
        await baseDomains.SaveChangesAsync(ct);
        return ToResponse(baseDomain, host);
    }

    /// <summary>Asks for a random label under the base domain: only the wildcard record can answer it.</summary>
    private async Task CheckDnsAsync(BaseDomain baseDomain, DockerHost host, CancellationToken ct)
    {
        var label = CheckLabelPrefix + RandomNumberGenerator.GetString(CheckAlphabet, CheckLabelRandomLength);
        if (!baseDomain.TryMakeHostname(label, out var probe, out _)) return;
        var result = await dns.CheckAsync(probe, Expected(host), ct);
        baseDomain.RecordDns(result.Status, DockerDomainMappings.WriteAddresses(result.Addresses), Now);
    }

    private static PublicAddresses Expected(DockerHost host) => new(host.PublicIpv4, host.PublicIpv6);

    private BaseDomainResponse ToResponse(BaseDomain b, DockerHost host)
    {
        // The wildcard records to create; the suggester takes hostnames, so build them on the base name and prefix "*.".
        var records = Fine.Contains(b.DnsStatus) || !Hostname.TryParse(b.Name, out var name, out _)
            ? []
            : suggester.Suggest([(name, DomainDnsStatus.Missing)], Expected(host))
                .Select(r => new DnsRecordResponse(r.Type, WildcardPrefix + r.Name, r.Value)).ToList();
        return new BaseDomainResponse(b.Id, b.Name, BaseDomainTargets.DockerHost, host.Id, host.Name, b.IsDefault,
            Enum.Parse<TimeOps.Contracts.Docker.DomainDnsStatus>(b.DnsStatus.ToString()), DockerDomainMappings.ReadAddresses(b.DnsAddressesJson),
            b.DnsCheckedAt, records, b.CreatedAt);
    }

    private static AuditEntry Entry(BaseDomain b, DockerHost host, string action) =>
        new(b.WorkspaceId, AuditCategory.Docker, action, AuditOutcome.Succeeded, AuditTargetType, b.Id.ToString(), b.Name,
            Details: new Dictionary<string, object?> { [HostDetail] = host.Name, [DefaultDetail] = b.IsDefault });
}
