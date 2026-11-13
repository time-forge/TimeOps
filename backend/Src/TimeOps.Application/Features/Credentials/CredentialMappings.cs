using TimeOps.Contracts.Credentials;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Credentials;

public static class CredentialMappings
{
    /// <summary>Display name of the generated workspace key (it has no name of its own).</summary>
    public const string WorkspaceKeyName = "TimeOps key";

    public static CredentialKind ToContract(this CredentialType type) => type switch
    {
        CredentialType.UsernamePassword => CredentialKind.UsernamePassword,
        CredentialType.SshKey => CredentialKind.SshKey,
        CredentialType.Token => CredentialKind.Token,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    public static CredentialType ToDomain(this CredentialKind kind) => kind switch
    {
        CredentialKind.UsernamePassword => CredentialType.UsernamePassword,
        CredentialKind.SshKey => CredentialType.SshKey,
        CredentialKind.Token => CredentialType.Token,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>"username_password", the contract's spelling (messages, audit details).</summary>
    public static string Label(this CredentialType type) =>
        System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(type.ToContract().ToString());

    public static CredentialResponse ToResponse(this Credential credential, IReadOnlyList<CredentialUsageResponse> usedBy) =>
        new(credential.Id, credential.Name ?? WorkspaceKeyName, credential.Type.ToContract(), credential.Description, credential.Username,
            credential.IsWorkspaceKey, credential.KeyAlgorithm, credential.KeyFingerprint, credential.PublicKey, credential.LastUsedAt,
            credential.CreatedAt, credential.UpdatedAt, usedBy);
}

/// <summary>Which kinds each consumer accepts (one place; consumers check with <see cref="Allows"/>).</summary>
public static class CredentialConsumers
{
    public const string Server = "a server";
    public const string GitRepository = "a Git repository";

    public static readonly IReadOnlyList<CredentialType> ServerKinds = [CredentialType.SshKey, CredentialType.UsernamePassword];
    public static readonly IReadOnlyList<CredentialType> GitKinds = [CredentialType.Token, CredentialType.UsernamePassword];

    public static bool Allows(IReadOnlyList<CredentialType> kinds, Credential credential) => kinds.Contains(credential.Type);

    public static Common.AppError NotSupported(Credential credential, string consumer, IReadOnlyList<CredentialType> kinds) =>
        CredentialErrors.KindNotSupported(credential.Type.Label(), consumer, kinds.Select(k => k.Label()));
}
