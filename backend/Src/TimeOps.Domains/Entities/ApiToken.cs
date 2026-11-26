using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

/// <summary>
/// A personal access token: lets an MCP client act as its <see cref="UserId"/>, narrowed to <see cref="Scopes"/> and to
/// the selected <see cref="Workspaces"/> (or all of them). Installation-level like <see cref="User"/> (no workspace id).
/// Only the SHA-256 of the token is stored; the token itself is shown once at creation.
/// Design: <c>docs/superpowers/specs/2026-11-26-api-tokens-design.md</c>.
/// </summary>
public sealed class ApiToken : AggregateRoot
{
    /// <summary>Every token starts with it, so a leaked token is recognisable.</summary>
    public const string TokenPrefix = "tops_";

    /// <summary>Characters of the token kept for display (<c>tops_AbCdEfG</c>).</summary>
    public const int DisplayPrefixLength = 12;

    /// <summary>SHA-256, lowercase hex.</summary>
    public const int TokenHashLength = 64;

    public const int NameMaxLength = 100;
    public const int ScopesMaxLength = 200;
    public const int MaxActivePerUser = 50;
    public const int DefaultExpiryDays = 90;

    public static readonly IReadOnlyList<int> ExpiryDayChoices = [7, 30, DefaultExpiryDays, 180, 365];

    /// <summary><see cref="LastUsedAt"/> is written at most this often (no database write per request).</summary>
    public static readonly TimeSpan LastUseWriteInterval = TimeSpan.FromMinutes(1);

    private readonly List<ApiTokenWorkspace> _workspaces = [];
    private string _scopes = null!;

    public ApiToken(Guid userId, string name, string tokenHash, string displayPrefix, IReadOnlyCollection<string> scopes,
        bool allWorkspaces, IReadOnlyCollection<Guid> workspaceIds, DateTime expiresAt, string createdBy, DateTime now)
        : base(createdBy, now)
    {
        if (userId == Guid.Empty) throw new ArgumentException("User id is required.", nameof(userId));
        if (!IsValidHash(tokenHash)) throw new ArgumentException("Token hash must be 64 lowercase hex characters.", nameof(tokenHash));
        if (displayPrefix.Length != DisplayPrefixLength || !displayPrefix.StartsWith(TokenPrefix, StringComparison.Ordinal))
            throw new ArgumentException($"Display prefix must be {DisplayPrefixLength} characters starting with {TokenPrefix}.", nameof(displayPrefix));
        if (expiresAt <= now) throw new ArgumentOutOfRangeException(nameof(expiresAt), "A token must expire after it is created.");

        UserId = userId;
        Name = ValidName(name);
        TokenHash = tokenHash;
        DisplayPrefix = displayPrefix;
        _scopes = JoinScopes(scopes);
        AllWorkspaces = allWorkspaces;
        SetWorkspaces(allWorkspaces, workspaceIds);
        ExpiresAt = expiresAt;
    }

    private ApiToken()
    {
    }

    public Guid UserId { get; private set; }

    public string Name { get; private set; } = null!;

    public string TokenHash { get; private set; } = null!;

    public string DisplayPrefix { get; private set; } = null!;

    public IReadOnlyList<string> Scopes => _scopes.Split(ApiTokenScopes.Separator);

    public bool AllWorkspaces { get; private set; }

    /// <summary>The selected workspaces; empty when <see cref="AllWorkspaces"/>.</summary>
    public IReadOnlyList<ApiTokenWorkspace> Workspaces => _workspaces;

    public DateTime ExpiresAt { get; private set; }

    public DateTime? LastUsedAt { get; private set; }

    public DateTime? RevokedAt { get; private set; }

    /// <summary>Not revoked and not expired (expired from <see cref="ExpiresAt"/> on).</summary>
    public bool IsActive(DateTime now) => RevokedAt is null && now < ExpiresAt;

    /// <summary>Revokes the token; revoking again keeps the first time.</summary>
    public void Revoke(DateTime now) => RevokedAt ??= now;

    /// <summary>Records a use; true when <see cref="LastUsedAt"/> changed (then the caller saves).</summary>
    public bool RecordUse(DateTime now)
    {
        if (LastUsedAt is { } last && now - last < LastUseWriteInterval) return false;
        LastUsedAt = now;
        return true;
    }

    public bool HasScope(string scope) => Scopes.Contains(scope);

    public bool AllowsWorkspace(Guid workspaceId) => AllWorkspaces || _workspaces.Any(w => w.WorkspaceId == workspaceId);

    private void SetWorkspaces(bool allWorkspaces, IReadOnlyCollection<Guid> workspaceIds)
    {
        if (allWorkspaces && workspaceIds.Count > 0)
            throw new ArgumentException("A token for all workspaces lists no workspace.", nameof(workspaceIds));
        if (!allWorkspaces && workspaceIds.Count == 0)
            throw new ArgumentException("Select at least one workspace, or all workspaces.", nameof(workspaceIds));
        if (workspaceIds.Contains(Guid.Empty)) throw new ArgumentException("Workspace id is required.", nameof(workspaceIds));
        foreach (var workspaceId in workspaceIds.Distinct()) _workspaces.Add(new ApiTokenWorkspace(Id, workspaceId));
    }

    private static string ValidName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Name is required.", nameof(name));
        var trimmed = name.Trim();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmed.Length, NameMaxLength, nameof(name));
        return trimmed;
    }

    private static string JoinScopes(IReadOnlyCollection<string> scopes)
    {
        if (scopes.Count == 0) throw new ArgumentException("At least one scope is required.", nameof(scopes));
        if (scopes.FirstOrDefault(s => !ApiTokenScopes.IsOffered(s)) is { } unknown)
            throw new ArgumentException($"Scope '{unknown}' is not offered.", nameof(scopes));
        var joined = string.Join(ApiTokenScopes.Separator, scopes.Distinct());
        ArgumentOutOfRangeException.ThrowIfGreaterThan(joined.Length, ScopesMaxLength, nameof(scopes));
        return joined;
    }

    private static bool IsValidHash(string hash) =>
        hash.Length == TokenHashLength && hash.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}

/// <summary>One workspace a <see cref="ApiToken"/> may use (the key is the pair).</summary>
public sealed class ApiTokenWorkspace
{
    internal ApiTokenWorkspace(Guid tokenId, Guid workspaceId)
    {
        TokenId = tokenId;
        WorkspaceId = workspaceId;
    }

    private ApiTokenWorkspace()
    {
    }

    public Guid TokenId { get; private set; }

    public Guid WorkspaceId { get; private set; }
}
