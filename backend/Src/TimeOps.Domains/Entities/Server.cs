using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

/// <summary>A machine TimeOps reaches over SSH. Its host key is pinned: a different key is never accepted.</summary>
public sealed class Server : AggregateRoot
{
    public const int NameMaxLength = 200;
    public const int HostMaxLength = 255;
    public const int UsernameMaxLength = 100;
    public const int HostKeyAlgorithmMaxLength = 50;
    public const int HostKeyFingerprintMaxLength = 100;
    public const int StatusReasonMaxLength = 1000;
    public const int DefaultPort = 22;
    public const int MinPort = 1;
    public const int MaxPort = 65535;

    public Server(Guid workspaceId, string name, string host, int port, string username, Guid credentialId,
        string hostKeyAlgorithm, string hostKeyFingerprint, DateTime now)
        : base(createdBy: null, createdAt: now)
    {
        if (workspaceId == Guid.Empty) throw new ArgumentException("Workspace id is required.", nameof(workspaceId));
        WorkspaceId = workspaceId;
        Name = ValidName(name);
        ApplyConnection(host, port, username, credentialId);
        TrustHostKey(hostKeyAlgorithm, hostKeyFingerprint, now);
        Status = ServerStatus.Unverified;
    }

    private Server()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public string Name { get; private set; } = null!;

    public string Host { get; private set; } = null!;

    public int Port { get; private set; }

    public string Username { get; private set; } = null!;

    public Guid CredentialId { get; private set; }

    public string HostKeyAlgorithm { get; private set; } = null!;

    public string HostKeyFingerprint { get; private set; } = null!;

    public DateTime HostKeyTrustedAt { get; private set; }

    public ServerStatus Status { get; private set; }

    public string? StatusReason { get; private set; }

    public ServerFacts? Facts { get; private set; }

    public DateTime? FactsGatheredAt { get; private set; }

    public ServerMetrics? LatestMetrics { get; private set; }

    public DateTime? LatestMetricsAt { get; private set; }

    public DateTime? LastConnectedAt { get; private set; }

    /// <summary>
    /// Changes whenever what TimeOps connects to changes (host, port, user, credential, trusted key). Concurrency
    /// token: a monitoring sample taken against the previous connection is discarded instead of overwriting it.
    /// </summary>
    public Guid ConnectionVersion { get; private set; }

    public void Rename(string name, DateTime now)
    {
        Name = ValidName(name);
        SetUpdatedBy(SystemActor, now);
    }

    public void UpdateConnection(string host, int port, string username, Guid credentialId, DateTime now)
    {
        if (host.Trim() != Host || port != Port || username.Trim() != Username || credentialId != CredentialId)
            ConnectionVersion = Guid.CreateVersion7();
        ApplyConnection(host, port, username, credentialId);
        SetUpdatedBy(SystemActor, now);
    }

    /// <summary>Pins the key the user confirmed; a new fingerprint resets the trust time.</summary>
    public void TrustHostKey(string algorithm, string fingerprint, DateTime now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(algorithm);
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(algorithm.Length, HostKeyAlgorithmMaxLength, nameof(algorithm));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(fingerprint.Length, HostKeyFingerprintMaxLength, nameof(fingerprint));
        if (fingerprint == HostKeyFingerprint && algorithm == HostKeyAlgorithm) return;

        HostKeyAlgorithm = algorithm;
        HostKeyFingerprint = fingerprint;
        HostKeyTrustedAt = now;
        ConnectionVersion = Guid.CreateVersion7();
    }

    public void RecordFacts(ServerFacts facts, DateTime now)
    {
        Facts = facts;
        FactsGatheredAt = now;
        LastConnectedAt = now;
    }

    /// <summary>A successful sample: <paramref name="warning"/> (e.g. unsupported distribution) keeps the server in Warning.</summary>
    public void RecordSample(ServerMetrics metrics, DateTime sampledAt, string? warning)
    {
        LatestMetrics = metrics;
        LatestMetricsAt = sampledAt;
        LastConnectedAt = sampledAt;
        SetStatus(warning is null ? ServerStatus.Ready : ServerStatus.Warning, warning);
    }

    public void MarkUnreachable(string reason) => SetStatus(ServerStatus.Unreachable, reason);

    /// <summary>Connected, but the sample could not be read (e.g. a restricted shell).</summary>
    public void RecordSampleFailure(string reason, DateTime now)
    {
        LastConnectedAt = now;
        SetStatus(ServerStatus.Warning, reason);
    }

    /// <summary>The server presented another host key: monitoring stops until the user trusts the new one.</summary>
    public void MarkHostKeyChanged(string reason) => SetStatus(ServerStatus.Warning, reason);

    private void SetStatus(ServerStatus status, string? reason)
    {
        Status = status;
        StatusReason = reason is null ? null : reason.Length > StatusReasonMaxLength ? reason[..StatusReasonMaxLength] : reason;
    }

    private void ApplyConnection(string host, int port, string username, Guid credentialId)
    {
        var trimmedHost = host.Trim();
        ArgumentException.ThrowIfNullOrWhiteSpace(trimmedHost, nameof(host));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmedHost.Length, HostMaxLength, nameof(host));
        ArgumentOutOfRangeException.ThrowIfLessThan(port, MinPort);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, MaxPort);
        var trimmedUser = username.Trim();
        ArgumentException.ThrowIfNullOrWhiteSpace(trimmedUser, nameof(username));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmedUser.Length, UsernameMaxLength, nameof(username));
        if (credentialId == Guid.Empty) throw new ArgumentException("Credential id is required.", nameof(credentialId));

        Host = trimmedHost;
        Port = port;
        Username = trimmedUser;
        CredentialId = credentialId;
    }

    private static string ValidName(string name)
    {
        var trimmed = name.Trim();
        ArgumentException.ThrowIfNullOrWhiteSpace(trimmed, nameof(name));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmed.Length, NameMaxLength, nameof(name));
        return trimmed;
    }
}
