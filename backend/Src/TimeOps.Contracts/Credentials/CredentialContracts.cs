namespace TimeOps.Contracts.Credentials;

/// <summary>What a credential holds (Jenkins "kinds"). Consumers accept some kinds only.</summary>
public enum CredentialKind
{
    /// <summary>Username with password: server SSH logins, Git HTTPS, registries.</summary>
    UsernamePassword,

    /// <summary>SSH private key (+ passphrase): servers.</summary>
    SshKey,

    /// <summary>A secret token (GitHub / GitLab PAT, access token) with an optional username: Git HTTPS, registries.</summary>
    Token,
}

/// <summary>A new library credential. Fill the secret fields of its kind: password; token; privateKey (+ passphrase).</summary>
/// <param name="Name">Unique in the workspace (≤ 200).</param>
/// <param name="Username">username_password: required. token: optional (Git: empty = the host's default). ssh_key: unused.</param>
public sealed record CreateCredentialRequest(string Name, CredentialKind Kind, string? Description, string? Username, string? Password,
    string? Token, string? PrivateKey, string? Passphrase);

/// <summary>The kind never changes. Secret fields: <b>null keeps</b> the stored secret, a value replaces it.</summary>
public sealed record UpdateCredentialRequest(string? Description, string? Username, string? Password, string? Token, string? PrivateKey,
    string? Passphrase);

public enum CredentialUsageType
{
    Server,
    SourceRepository,
}

/// <summary>Something that logs in with the credential.</summary>
public sealed record CredentialUsageResponse(CredentialUsageType Type, Guid Id, string Name);

/// <param name="IsWorkspaceKey">The workspace's generated "TimeOps key": read only, cannot be deleted.</param>
/// <param name="PublicKey">The TimeOps key's public key (others: null).</param>
/// <remarks>No secret field: secrets are write-only.</remarks>
public sealed record CredentialResponse(
    Guid Id,
    string Name,
    CredentialKind Kind,
    string? Description,
    string? Username,
    bool IsWorkspaceKey,
    string? KeyAlgorithm,
    string? KeyFingerprint,
    string? PublicKey,
    DateTime? LastUsedAt,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    IReadOnlyList<CredentialUsageResponse> UsedBy);
