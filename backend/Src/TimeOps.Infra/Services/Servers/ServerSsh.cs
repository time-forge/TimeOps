using System.Diagnostics;
using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Servers;
using TimeOps.Contracts.Servers;
using TimeOps.Domains.Entities;
using TimeOps.Provisioning.Facts;
using TimeOps.Provisioning.Metrics;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Infra.Services.Servers;

/// <summary>What one SSH visit to a server learned.</summary>
public sealed record ProbeResult(HostKeyInfo HostKey, MachineFacts? Facts, MachineMetrics? Metrics, int LatencyMs);

/// <summary>The encrypted JSON of a credential (purpose <c>credential</c>); the fields of its kind are set.</summary>
internal sealed record CredentialSecret(string? Password, string? PrivateKey, string? Passphrase, string? Token = null);

/// <summary>
/// SSH plumbing shared by the server services: credential encryption, auth resolution and one "probe" visit.
/// Not a use case (no <c>*Service</c> suffix): registered explicitly in <c>InfraSetup</c>.
/// </summary>
public sealed class ServerSsh(ISshConnector connector, ISecretProtector secrets, IOptions<MonitoringOptions> options)
{
    private const string UnknownAuthMessage = "Unknown auth.";

    private MonitoringOptions Options => options.Value;

    public static SshAuth ToSshAuth(ServerAuth auth) => auth switch
    {
        PasswordServerAuth p => new PasswordAuth(p.Password),
        SshKeyServerAuth k => new PrivateKeyAuth(k.PrivateKey, string.IsNullOrEmpty(k.Passphrase) ? null : k.Passphrase),
        _ => throw new ArgumentOutOfRangeException(nameof(auth), auth.GetType().Name, UnknownAuthMessage),
    };

    public SshAuth Decrypt(Credential credential)
    {
        var secret = secrets.DecryptJson<CredentialSecret>(credential.SecretCiphertext, Scope(credential.WorkspaceId));
        return credential.Type == CredentialType.UsernamePassword
            ? new PasswordAuth(secret.Password!)
            : new PrivateKeyAuth(secret.PrivateKey!, secret.Passphrase);
    }

    /// <summary>Validates (an SSH key is parsed) and encrypts; throws <see cref="SshConnectException"/> (InvalidKey).</summary>
    public (CredentialType Type, string Ciphertext, string? KeyAlgorithm, string? KeyFingerprint) Encrypt(Guid workspaceId, ServerAuth auth)
    {
        var scope = Scope(workspaceId);
        switch (auth)
        {
            case PasswordServerAuth p:
                return (CredentialType.UsernamePassword, secrets.EncryptJson(new CredentialSecret(p.Password, null, null), scope), null, null);
            case SshKeyServerAuth k:
                var passphrase = string.IsNullOrEmpty(k.Passphrase) ? null : k.Passphrase;
                var key = SshKeyInspector.Inspect(k.PrivateKey, passphrase);
                return (CredentialType.SshKey,
                    secrets.EncryptJson(new CredentialSecret(null, k.PrivateKey, passphrase), scope), key.Algorithm, key.Fingerprint);
            default:
                throw new ArgumentOutOfRangeException(nameof(auth), auth.GetType().Name, UnknownAuthMessage);
        }
    }

    /// <summary>An open session with the server's pinned host key (runs, monitoring).</summary>
    public Task<IRemoteShell> ConnectPinnedAsync(Server server, Credential credential, CancellationToken ct) =>
        connector.ConnectAsync(new SshTarget(server.Host, server.Port, server.Username, Decrypt(credential)), server.HostKeyFingerprint,
            Options.ConnectTimeout, ct);

    /// <summary>Connects (pinned key when <paramref name="expectedFingerprint"/> is set), then reads facts and/or metrics.</summary>
    public async Task<ProbeResult> ProbeAsync(SshTarget target, string? expectedFingerprint, bool facts, bool metrics, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        await using var shell = await connector.ConnectAsync(target, expectedFingerprint, Options.ConnectTimeout, ct);
        var latency = (int)watch.ElapsedMilliseconds;

        var machine = facts ? await FactsCollector.GatherAsync(shell, Options.CommandTimeout, ct) : null;
        var sample = metrics && machine?.IsLinux != false ? await MetricsCollector.SampleAsync(shell, Options.CommandTimeout, ct) : null;
        return new ProbeResult(shell.HostKey, machine, sample, latency);
    }

    public static ServerFacts ToDomain(MachineFacts f) =>
        new(f.Hostname, f.Os, f.OsId, f.OsVersion, f.Kernel, f.Arch, f.CpuModel, f.CpuCores, f.MemoryTotalBytes, f.DiskTotalBytes,
            f.K3sVersion, f.DockerVersion,
            f.Disks.Select(d => new ServerDisk(d.Name, d.SizeBytes, d.Kind, d.Model, d.MountPoint, d.FsType,
                d.Partitions.Select(p => new ServerPartition(p.Name, p.SizeBytes, p.MountPoint, p.FsType)).ToList())).ToList());

    public static TimeOps.Domains.Entities.ServerMetrics ToDomain(MachineMetrics m) =>
        new(m.CpuPercent, m.Load1, m.Load5, m.Load15, m.MemoryUsedBytes, m.MemoryTotalBytes, m.DiskUsedBytes, m.DiskTotalBytes,
            m.UptimeSeconds, m.Filesystems.Select(f => new ServerFilesystem(f.MountPoint, f.Device, f.FsType, f.TotalBytes, f.UsedBytes)).ToList());

    /// <summary>Status warning for a successful sample: null when the distribution is supported (or facts unknown).</summary>
    public static string? Warning(ServerFacts? facts) =>
        facts is null || MachineFacts.SupportedDistributions.Contains(facts.OsId)
            ? null
            : ServerStatusReasons.UnsupportedDistribution(ServerMappings.OsLabel(facts)!);

    private static SecretScope Scope(Guid workspaceId) => new(workspaceId, SecretPurposes.Credential);
}
