using System.Text.RegularExpressions;
using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

/// <summary>How TimeOps authenticates to a source repository. SSH keys and GitHub App come later.</summary>
public enum SourceAuthType
{
    /// <summary>Public repository.</summary>
    None,

    /// <summary>HTTPS username + token (PAT, project / access token), sent as a Basic auth header.</summary>
    Token,
}

/// <summary>
/// A Git repository connected to a workspace (Argo CD's "repository"). The token is stored only as
/// <c>ISecretProtector</c> ciphertext (purpose <c>source-token</c>). <see cref="NormalizedUrl"/> is the engine's
/// normalized form (lowercase host, no <c>.git</c>): one repository is connected once per workspace. The name never changes.
/// </summary>
public sealed partial class SourceRepository : AggregateRoot
{
    public const int NameMaxLength = 63;
    public const int UrlMaxLength = 500;
    public const int DescriptionMaxLength = 500;
    public const int UsernameMaxLength = 200;
    public const int TokenMaxLength = 2000;
    public const int TokenCiphertextMaxLength = 4000;
    public const int TestMessageMaxLength = 500;
    public const int ShaMaxLength = 64;

    /// <summary>Lowercase letters, digits and hyphens; starts and ends with a letter or digit.</summary>
    public const string NamePattern = "^[a-z0-9](?:[a-z0-9-]*[a-z0-9])?$";

    public SourceRepository(Guid workspaceId, string name, string url, string normalizedUrl, string? description, SourceAuthType authType,
        string? username, string? tokenCiphertext, string createdBy, DateTime now)
        : base(createdBy, now)
    {
        if (workspaceId == Guid.Empty) throw new ArgumentException("Workspace id is required.", nameof(workspaceId));
        if (!IsValidName(name)) throw new ArgumentException("Invalid repository name.", nameof(name));
        WorkspaceId = workspaceId;
        Name = name;
        Apply(url, normalizedUrl, description, authType, username, tokenCiphertext);
    }

    private SourceRepository()
    {
    }

    public Guid WorkspaceId { get; private set; }
    public string Name { get; private set; } = null!;
    public string Url { get; private set; } = null!;
    public string NormalizedUrl { get; private set; } = null!;
    public string? Description { get; private set; }
    public SourceAuthType AuthType { get; private set; }

    /// <summary>Plain text (not a secret); null = the host's default (engine).</summary>
    public string? Username { get; private set; }

    public string? TokenCiphertext { get; private set; }

    public DateTime? LastTestedAt { get; private set; }
    public bool? LastTestOk { get; private set; }
    public string? LastTestMessage { get; private set; }
    public string? LastTestSha { get; private set; }

    public bool HasToken => TokenCiphertext is not null;

    public static bool IsValidName(string? name) =>
        !string.IsNullOrEmpty(name) && name.Length <= NameMaxLength && NameRegex().IsMatch(name);

    /// <summary>
    /// New connection settings. <paramref name="tokenCiphertext"/> null keeps the stored token while the auth stays
    /// <see cref="SourceAuthType.Token"/>; <see cref="SourceAuthType.None"/> always clears it. A changed connection makes
    /// the last test stale, so it is cleared.
    /// </summary>
    public void Update(string url, string normalizedUrl, string? description, SourceAuthType authType, string? username,
        string? tokenCiphertext, string actor, DateTime now)
    {
        var connectionChanged = url != Url || authType != AuthType || Clean(username) != Username || tokenCiphertext is not null;
        Apply(url, normalizedUrl, description, authType, username, tokenCiphertext ?? (authType == SourceAuthType.Token ? TokenCiphertext : null));
        if (connectionChanged)
        {
            LastTestedAt = null;
            LastTestOk = null;
            LastTestMessage = null;
            LastTestSha = null;
        }
        SetUpdatedBy(actor, now);
    }

    public void RecordTest(bool ok, string? message, string? sha, DateTime now)
    {
        if (sha?.Length > ShaMaxLength) throw new ArgumentOutOfRangeException(nameof(sha));
        LastTestedAt = now;
        LastTestOk = ok;
        LastTestMessage = message is { Length: > TestMessageMaxLength } ? message[..TestMessageMaxLength] : message;
        LastTestSha = sha;
    }

    private void Apply(string url, string normalizedUrl, string? description, SourceAuthType authType, string? username, string? tokenCiphertext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedUrl);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(url.Length, UrlMaxLength, nameof(url));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(normalizedUrl.Length, UrlMaxLength, nameof(normalizedUrl));
        var cleanDescription = Clean(description);
        if (cleanDescription?.Length > DescriptionMaxLength) throw new ArgumentOutOfRangeException(nameof(description));
        var cleanUsername = Clean(username);
        if (cleanUsername?.Length > UsernameMaxLength) throw new ArgumentOutOfRangeException(nameof(username));
        if (tokenCiphertext?.Length > TokenCiphertextMaxLength) throw new ArgumentOutOfRangeException(nameof(tokenCiphertext));
        if (authType == SourceAuthType.Token && tokenCiphertext is null)
            throw new ArgumentException("Token authentication needs a token.", nameof(tokenCiphertext));

        Url = url;
        NormalizedUrl = normalizedUrl;
        Description = cleanDescription;
        AuthType = authType;
        Username = authType == SourceAuthType.Token ? cleanUsername : null;
        TokenCiphertext = authType == SourceAuthType.Token ? tokenCiphertext : null;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [GeneratedRegex(NamePattern)]
    private static partial Regex NameRegex();
}
