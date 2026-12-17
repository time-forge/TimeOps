using TimeOps.Domains.Entities;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.ApiTokenTest;

/// <summary>Rules of the <see cref="ApiToken"/> aggregate (no database).</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class ApiTokenEntityTests
{
    private static readonly DateTime Now = new(2026, 11, 26, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Expires = Now.AddDays(ApiToken.DefaultExpiryDays);
    private static readonly Guid UserId = Guid.CreateVersion7();
    private static readonly Guid WorkspaceA = Guid.CreateVersion7();
    private static readonly Guid WorkspaceB = Guid.CreateVersion7();
    private static readonly string Hash = new('a', ApiToken.TokenHashLength);
    private const string Prefix = "tops_AbCdEfG";
    private const string Actor = "tester";

    private static ApiToken Create(
        Guid? userId = null, string name = "Claude Code", string? hash = null, string prefix = Prefix,
        IReadOnlyCollection<string>? scopes = null, bool allWorkspaces = false, IReadOnlyCollection<Guid>? workspaceIds = null,
        DateTime? expiresAt = null) =>
        new(userId ?? UserId, name, hash ?? Hash, prefix, scopes ?? [ApiTokenScopes.McpRead], allWorkspaces,
            workspaceIds ?? (allWorkspaces ? [] : [WorkspaceA]), expiresAt ?? Expires, Actor, Now);

    [Fact]
    public void Create_Valid_TrimsNameAndKeepsValues()
    {
        var token = Create(name: "  Claude Code  ", workspaceIds: [WorkspaceA, WorkspaceB]);

        Assert.Equal("Claude Code", token.Name);
        Assert.Equal(UserId, token.UserId);
        Assert.Equal(Hash, token.TokenHash);
        Assert.Equal(Prefix, token.DisplayPrefix);
        Assert.Equal([ApiTokenScopes.McpRead], token.Scopes);
        Assert.False(token.AllWorkspaces);
        Assert.Equal([WorkspaceA, WorkspaceB], token.Workspaces.Select(w => w.WorkspaceId));
        Assert.All(token.Workspaces, w => Assert.Equal(token.Id, w.TokenId));
        Assert.Equal(Expires, token.ExpiresAt);
        Assert.Null(token.LastUsedAt);
        Assert.Null(token.RevokedAt);
    }

    [Fact]
    public void Create_DuplicateWorkspaceIds_StoresEachOnce() =>
        Assert.Equal([WorkspaceA, WorkspaceB],
            Create(workspaceIds: [WorkspaceA, WorkspaceA, WorkspaceB]).Workspaces.Select(w => w.WorkspaceId));

    [Fact]
    public void Create_TwoScopes_KeepsBoth() =>
        Assert.Equal([ApiTokenScopes.McpRead, ApiTokenScopes.McpLogs],
            Create(scopes: [ApiTokenScopes.McpRead, ApiTokenScopes.McpLogs]).Scopes);

    public static TheoryData<string> InvalidCases() =>
    [
        "empty user", "blank name", "long name", "short hash", "uppercase hash", "non-hex hash", "prefix without tops_",
        "prefix length", "no scopes", "write scope", "unknown scope", "selected without ids", "all with ids",
        "empty workspace id", "expired at creation",
    ];

    [Theory]
    [MemberData(nameof(InvalidCases))]
    public void Create_Invalid_Throws(string invalid)
    {
        Func<ApiToken> create = invalid switch
        {
            "empty user" => () => Create(userId: Guid.Empty),
            "blank name" => () => Create(name: "   "),
            "long name" => () => Create(name: new string('n', ApiToken.NameMaxLength + 1)),
            "short hash" => () => Create(hash: new string('a', ApiToken.TokenHashLength - 1)),
            "uppercase hash" => () => Create(hash: new string('A', ApiToken.TokenHashLength)),
            "non-hex hash" => () => Create(hash: new string('g', ApiToken.TokenHashLength)),
            "prefix without tops_" => () => Create(prefix: "toks_AbCdEfG"),
            "prefix length" => () => Create(prefix: "tops_AbC"),
            "no scopes" => () => Create(scopes: []),
            "write scope" => () => Create(scopes: [ApiTokenScopes.McpWrite]),
            "unknown scope" => () => Create(scopes: ["admin"]),
            "selected without ids" => () => Create(workspaceIds: Array.Empty<Guid>()),
            "all with ids" => () => Create(allWorkspaces: true, workspaceIds: [WorkspaceA]),
            "empty workspace id" => () => Create(workspaceIds: [Guid.Empty]),
            "expired at creation" => () => Create(expiresAt: Now),
            _ => throw new ArgumentOutOfRangeException(nameof(invalid)),
        };

        Assert.ThrowsAny<ArgumentException>(() => create());
    }

    [Fact]
    public void IsActive_ReflectsExpiryAndRevocation()
    {
        var token = Create();
        Assert.True(token.IsActive(Now));
        Assert.False(token.IsActive(Expires));

        token.Revoke(Now);
        Assert.False(token.IsActive(Now));
    }

    [Fact]
    public void Revoke_Twice_KeepsFirstTime()
    {
        var token = Create();

        token.Revoke(Now);
        token.Revoke(Now.AddHours(1));

        Assert.Equal(Now, token.RevokedAt);
    }

    [Fact]
    public void RecordUse_WritesAtMostOncePerMinute()
    {
        var token = Create();

        Assert.True(token.RecordUse(Now));
        Assert.Equal(Now, token.LastUsedAt);
        Assert.False(token.RecordUse(Now.AddSeconds(30)));
        Assert.Equal(Now, token.LastUsedAt);
        Assert.True(token.RecordUse(Now.Add(ApiToken.LastUseWriteInterval)));
        Assert.Equal(Now.Add(ApiToken.LastUseWriteInterval), token.LastUsedAt);
    }

    [Fact]
    public void AllowsWorkspace_SelectedVsAll()
    {
        var selected = Create(workspaceIds: [WorkspaceA]);
        Assert.True(selected.AllowsWorkspace(WorkspaceA));
        Assert.False(selected.AllowsWorkspace(WorkspaceB));

        var all = Create(allWorkspaces: true);
        Assert.True(all.AllowsWorkspace(WorkspaceB));
    }

    [Fact]
    public void HasScope_OnlyGrantedScopes()
    {
        var token = Create(scopes: [ApiTokenScopes.McpRead]);

        Assert.True(token.HasScope(ApiTokenScopes.McpRead));
        Assert.False(token.HasScope(ApiTokenScopes.McpLogs));
    }
}
