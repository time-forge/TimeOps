using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

public enum CredentialType
{
    Password,
    SshKey,
}

/// <summary>
/// A login secret (password or SSH private key), encrypted with <c>ISecretProtector</c>. Servers reference one;
/// <see cref="Name"/> null = private to its server (deleted with it), set = reusable within the workspace.
/// </summary>
public sealed class Credential : AggregateRoot
{
    public const int NameMaxLength = 200;
    public const int SecretCiphertextMaxLength = 16000;
    public const int KeyAlgorithmMaxLength = 20;
    public const int KeyFingerprintMaxLength = 100;

    // Plaintext limits: their JSON, encrypted (≈1.4× + header), must fit SecretCiphertextMaxLength.
    public const int PasswordMaxLength = 1000;
    public const int PrivateKeyMaxLength = 8000;
    public const int PassphraseMaxLength = 500;

    public Credential(Guid workspaceId, string? name, CredentialType type, string secretCiphertext,
        string? keyAlgorithm, string? keyFingerprint, DateTime now)
        : base(createdBy: null, createdAt: now)
    {
        if (workspaceId == Guid.Empty) throw new ArgumentException("Workspace id is required.", nameof(workspaceId));
        WorkspaceId = workspaceId;
        Name = Normalize(name);
        Apply(type, secretCiphertext, keyAlgorithm, keyFingerprint);
    }

    private Credential()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public string? Name { get; private set; }

    public CredentialType Type { get; private set; }

    public string SecretCiphertext { get; private set; } = null!;

    public string? KeyAlgorithm { get; private set; }

    public string? KeyFingerprint { get; private set; }

    public DateTime? LastUsedAt { get; private set; }

    public bool IsPrivate => Name is null;

    /// <summary>New secret for every server using this credential.</summary>
    public void Replace(CredentialType type, string secretCiphertext, string? keyAlgorithm, string? keyFingerprint, DateTime now)
    {
        Apply(type, secretCiphertext, keyAlgorithm, keyFingerprint);
        SetUpdatedBy(SystemActor, now);
    }

    public void MarkUsed(DateTime now) => LastUsedAt = now;

    private void Apply(CredentialType type, string secretCiphertext, string? keyAlgorithm, string? keyFingerprint)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secretCiphertext);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(secretCiphertext.Length, SecretCiphertextMaxLength, nameof(secretCiphertext));
        if (type == CredentialType.SshKey && (keyAlgorithm is null || keyFingerprint is null))
            throw new ArgumentException("SSH key credentials need the key algorithm and fingerprint.");
        if (keyAlgorithm?.Length > KeyAlgorithmMaxLength) throw new ArgumentOutOfRangeException(nameof(keyAlgorithm));
        if (keyFingerprint?.Length > KeyFingerprintMaxLength) throw new ArgumentOutOfRangeException(nameof(keyFingerprint));

        Type = type;
        SecretCiphertext = secretCiphertext;
        KeyAlgorithm = type == CredentialType.SshKey ? keyAlgorithm : null;
        KeyFingerprint = type == CredentialType.SshKey ? keyFingerprint : null;
    }

    private static string? Normalize(string? name)
    {
        var trimmed = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        if (trimmed?.Length > NameMaxLength) throw new ArgumentOutOfRangeException(nameof(name));
        return trimmed;
    }
}
