using System.Text.RegularExpressions;
using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

/// <summary>Legacy (before the credential library): how a repository authenticated. Only the one-time move reads it.</summary>
public enum SourceAuthType
{
    None,
    Token,
}

/// <summary>
/// A Git repository connected to a workspace (Argo CD's "repository"). It logs in with a credential of the workspace
/// library (<see cref="CredentialId"/>; null = public). <see cref="NormalizedUrl"/> is the engine's normalized form
/// (lowercase host, no <c>.git</c>): one repository is connected once per workspace. The name never changes.
/// </summary>
public sealed partial class SourceRepository : AggregateRoot
{
    public const int NameMaxLength = 63;
    public const int UrlMaxLength = 500;
    public const int DescriptionMaxLength = 500;
    public const int UsernameMaxLength = 200;
    public const int TokenCiphertextMaxLength = 4000;
    public const int TestMessageMaxLength = 500;
    public const int ShaMaxLength = 64;

    /// <summary>Lowercase letters, digits and hyphens; starts and ends with a letter or digit.</summary>
    public const string NamePattern = "^[a-z0-9](?:[a-z0-9-]*[a-z0-9])?$";

    public SourceRepository(Guid workspaceId, string name, string url, string normalizedUrl, string? description, Guid? credentialId,
        string createdBy, DateTime now)
        : base(createdBy, now)
    {
        if (workspaceId == Guid.Empty) throw new ArgumentException("Workspace id is required.", nameof(workspaceId));
        if (!IsValidName(name)) throw new ArgumentException("Invalid repository name.", nameof(name));
        WorkspaceId = workspaceId;
        Name = name;
        Apply(url, normalizedUrl, description, credentialId);
    }

    private SourceRepository()
    {
    }

    public Guid WorkspaceId { get; private set; }
    public string Name { get; private set; } = null!;
    public string Url { get; private set; } = null!;
    public string NormalizedUrl { get; private set; } = null!;
    public string? Description { get; private set; }

    /// <summary>The credential it logs in with (<c>token</c> or <c>username_password</c>); null = public repository.</summary>
    public Guid? CredentialId { get; private set; }

    /// <summary>Legacy columns, cleared by the one-time move into the credential library; never written otherwise.</summary>
    public SourceAuthType LegacyAuthType { get; private set; }

    public string? LegacyUsername { get; private set; }
    public string? LegacyTokenCiphertext { get; private set; }

    public DateTime? LastTestedAt { get; private set; }
    public bool? LastTestOk { get; private set; }
    public string? LastTestMessage { get; private set; }
    public string? LastTestSha { get; private set; }

    public static bool IsValidName(string? name) =>
        !string.IsNullOrEmpty(name) && name.Length <= NameMaxLength && NameRegex().IsMatch(name);

    /// <summary>New connection settings; a changed URL or credential makes the last test stale, so it is cleared.</summary>
    public void Update(string url, string normalizedUrl, string? description, Guid? credentialId, string actor, DateTime now)
    {
        var connectionChanged = url != Url || credentialId != CredentialId;
        Apply(url, normalizedUrl, description, credentialId);
        // Choosing the connection now replaces whatever the legacy token was (it was never moved, or is unreadable).
        DropLegacyToken();
        if (connectionChanged) ClearTest();
        SetUpdatedBy(actor, now);
    }

    /// <summary>The one-time move: the legacy token now lives in <paramref name="credentialId"/>.</summary>
    public void MoveLegacyToken(Guid credentialId)
    {
        if (credentialId == Guid.Empty) throw new ArgumentException("A credential is required.", nameof(credentialId));
        CredentialId = credentialId;
        DropLegacyToken();
    }

    /// <summary>
    /// The one-time move could not read the legacy token (the encryption keys changed): drop it and say so on the last
    /// test, so the repository shows "pick a credential" instead of silently acting as public.
    /// </summary>
    public void AbandonLegacyToken(string message, DateTime now)
    {
        DropLegacyToken();
        RecordTest(false, message, null, now);
    }

    private void DropLegacyToken()
    {
        LegacyAuthType = SourceAuthType.None;
        LegacyUsername = null;
        LegacyTokenCiphertext = null;
    }

    public void RecordTest(bool ok, string? message, string? sha, DateTime now)
    {
        if (sha?.Length > ShaMaxLength) throw new ArgumentOutOfRangeException(nameof(sha));
        LastTestedAt = now;
        LastTestOk = ok;
        LastTestMessage = message is { Length: > TestMessageMaxLength } ? message[..TestMessageMaxLength] : message;
        LastTestSha = sha;
    }

    private void ClearTest()
    {
        LastTestedAt = null;
        LastTestOk = null;
        LastTestMessage = null;
        LastTestSha = null;
    }

    private void Apply(string url, string normalizedUrl, string? description, Guid? credentialId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedUrl);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(url.Length, UrlMaxLength, nameof(url));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(normalizedUrl.Length, UrlMaxLength, nameof(normalizedUrl));
        var cleanDescription = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (cleanDescription?.Length > DescriptionMaxLength) throw new ArgumentOutOfRangeException(nameof(description));
        if (credentialId == Guid.Empty) throw new ArgumentException("Use null for no credential.", nameof(credentialId));
        Url = url;
        NormalizedUrl = normalizedUrl;
        Description = cleanDescription;
        CredentialId = credentialId;
    }

    [GeneratedRegex(NamePattern)]
    private static partial Regex NameRegex();
}
