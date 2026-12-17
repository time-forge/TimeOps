using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.ApiTokenTest;

/// <summary><see cref="IApiTokenRepository"/> on the real database (both providers).</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class ApiTokenRepositoryTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private static readonly DateTime Now = new(2026, 11, 26, 8, 0, 0, DateTimeKind.Utc);
    private const string Prefix = "tops_AbCdEfG";
    private const string Actor = "tester";
    private const string EmailDomain = "@timeops.test";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string NewHash() => Convert.ToHexStringLower(SHA256.HashData(Guid.NewGuid().ToByteArray()));

    private static ApiToken NewToken(Guid userId, string name = "Claude Code", string? hash = null, IReadOnlyCollection<Guid>? workspaceIds = null,
        bool allWorkspaces = false, DateTime? now = null, DateTime? expiresAt = null)
    {
        var created = now ?? Now;
        return new ApiToken(userId, name, hash ?? NewHash(), Prefix, [ApiTokenScopes.McpRead, ApiTokenScopes.McpLogs], allWorkspaces,
            workspaceIds ?? [], expiresAt ?? created.AddDays(ApiToken.DefaultExpiryDays), Actor, created);
    }

    private async Task<User> CreateUserAsync()
    {
        // First-run setup only works while no user exists: complete it before adding users directly.
        await api.CreateSignedInClientAsync();
        using var scope = api.Services.CreateScope();
        var user = new User($"{Guid.NewGuid():N}{EmailDomain}", Now);
        var created = await scope.ServiceProvider.GetRequiredService<UserManager<User>>().CreateAsync(user);
        Assert.True(created.Succeeded);
        return user;
    }

    private async Task AddAsync(params ApiToken[] tokens)
    {
        using var scope = api.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IApiTokenRepository>();
        foreach (var token in tokens) await repository.AddAsync(token, Ct);
        await repository.SaveChangesAsync(Ct);
    }

    private async Task<T> ReadAsync<T>(Func<IApiTokenRepository, Task<T>> read)
    {
        using var scope = api.Services.CreateScope();
        return await read(scope.ServiceProvider.GetRequiredService<IApiTokenRepository>());
    }

    [Fact]
    public async Task Add_RoundTrips_AllColumnsUtc()
    {
        var user = await CreateUserAsync();
        var ws = await TestWorkspace.CreateAsync(api);
        var token = NewToken(user.Id, workspaceIds: [ws.Id]);
        token.RecordUse(Now.AddMinutes(5));
        token.Revoke(Now.AddMinutes(10));
        await AddAsync(token);

        var stored = await ReadAsync(r => r.FindByHashAsync(token.TokenHash, Ct));

        Assert.NotNull(stored);
        Assert.Equal((token.Id, "Claude Code", Prefix, false), (stored.Id, stored.Name, stored.DisplayPrefix, stored.AllWorkspaces));
        Assert.Equal([ApiTokenScopes.McpRead, ApiTokenScopes.McpLogs], stored.Scopes);
        Assert.Equal([ws.Id], stored.Workspaces.Select(w => w.WorkspaceId));
        Assert.Equal((token.ExpiresAt, Now.AddMinutes(5), Now.AddMinutes(10)), (stored.ExpiresAt, stored.LastUsedAt, stored.RevokedAt));
        Assert.All([stored.ExpiresAt, stored.LastUsedAt!.Value, stored.RevokedAt!.Value, stored.CreatedAt], t => Assert.Equal(DateTimeKind.Utc, t.Kind));
    }

    [Fact]
    public async Task Add_SameHashTwice_Throws()
    {
        var user = await CreateUserAsync();
        var hash = NewHash();
        await AddAsync(NewToken(user.Id, hash: hash, allWorkspaces: true));

        await Assert.ThrowsAsync<DbUpdateException>(() => AddAsync(NewToken(user.Id, name: "Other", hash: hash, allWorkspaces: true)));
    }

    [Fact]
    public async Task FindForUser_OtherUsersToken_ReturnsNull()
    {
        var owner = await CreateUserAsync();
        var other = await CreateUserAsync();
        var token = NewToken(owner.Id, allWorkspaces: true);
        await AddAsync(token);

        Assert.NotNull(await ReadAsync(r => r.FindForUserAsync(owner.Id, token.Id, Ct)));
        Assert.Null(await ReadAsync(r => r.FindForUserAsync(other.Id, token.Id, Ct)));
        Assert.NotNull(await ReadAsync(r => r.FindAsync(token.Id, Ct)));
    }

    [Fact]
    public async Task ListForUser_NewestFirst_OnlyOwn()
    {
        var owner = await CreateUserAsync();
        var other = await CreateUserAsync();
        var first = NewToken(owner.Id, name: "first", allWorkspaces: true, now: Now);
        var second = NewToken(owner.Id, name: "second", allWorkspaces: true, now: Now.AddMinutes(1));
        var third = NewToken(owner.Id, name: "third", allWorkspaces: true, now: Now.AddMinutes(2));
        await AddAsync(first, third, second, NewToken(other.Id, allWorkspaces: true));

        var list = await ReadAsync(r => r.ListForUserAsync(owner.Id, Ct));

        Assert.Equal(["third", "second", "first"], list.Select(t => t.Name));
        Assert.Contains(await ReadAsync(r => r.ListAllAsync(Ct)), t => t.UserId == other.Id);
    }

    [Fact]
    public async Task CountActive_IgnoresRevokedAndExpired()
    {
        var user = await CreateUserAsync();
        var revoked = NewToken(user.Id, name: "revoked", allWorkspaces: true);
        revoked.Revoke(Now);
        await AddAsync(
            NewToken(user.Id, name: "active", allWorkspaces: true, expiresAt: Now.AddDays(30)),
            revoked,
            NewToken(user.Id, name: "expiring", allWorkspaces: true, expiresAt: Now.AddDays(1)));

        Assert.Equal(1, await ReadAsync(r => r.CountActiveForUserAsync(user.Id, Now.AddDays(2), Ct)));
    }

    [Fact]
    public async Task NameExists_ActiveOnly_ExactMatch()
    {
        var user = await CreateUserAsync();
        var active = NewToken(user.Id, name: "Claude Code", allWorkspaces: true);
        await AddAsync(active, NewToken(user.Id, name: "Old", allWorkspaces: true, expiresAt: Now.AddDays(1)));
        var later = Now.AddDays(2);

        Assert.True(await ReadAsync(r => r.NameExistsAsync(user.Id, "Claude Code", later, Ct)));
        Assert.False(await ReadAsync(r => r.NameExistsAsync(user.Id, "claude code", later, Ct)));
        Assert.True(await ReadAsync(r => r.NameExistsAsync(user.Id, "  Claude Code ", later, Ct)));
        Assert.False(await ReadAsync(r => r.NameExistsAsync(user.Id, "Old", later, Ct)));

        using (var scope = api.Services.CreateScope())
        {
            var repository = scope.ServiceProvider.GetRequiredService<IApiTokenRepository>();
            (await repository.FindAsync(active.Id, Ct))!.Revoke(later);
            await repository.SaveChangesAsync(Ct);
        }

        Assert.False(await ReadAsync(r => r.NameExistsAsync(user.Id, "Claude Code", later, Ct)));
    }

    [Fact]
    public async Task ListUnrevokedForUser_ReturnsTrackedUnrevoked()
    {
        var user = await CreateUserAsync();
        var other = await CreateUserAsync();
        var alreadyRevoked = NewToken(user.Id, name: "gone", allWorkspaces: true);
        alreadyRevoked.Revoke(Now);
        await AddAsync(NewToken(user.Id, name: "a", allWorkspaces: true), NewToken(user.Id, name: "b", allWorkspaces: true), alreadyRevoked,
            NewToken(other.Id, allWorkspaces: true));

        using (var scope = api.Services.CreateScope())
        {
            var repository = scope.ServiceProvider.GetRequiredService<IApiTokenRepository>();
            var unrevoked = await repository.ListUnrevokedForUserAsync(user.Id, Ct);
            Assert.Equal(["a", "b"], unrevoked.Select(t => t.Name).Order());
            foreach (var token in unrevoked) token.Revoke(Now.AddHours(1));
            await repository.SaveChangesAsync(Ct);
        }

        Assert.Equal(0, await ReadAsync(r => r.CountActiveForUserAsync(user.Id, Now.AddHours(2), Ct)));
        Assert.Equal(1, await ReadAsync(r => r.CountActiveForUserAsync(other.Id, Now.AddHours(2), Ct)));
        Assert.Equal(Now, (await ReadAsync(r => r.FindAsync(alreadyRevoked.Id, Ct)))!.RevokedAt);
    }

    [Fact]
    public async Task DeleteUser_RemovesTokens()
    {
        var user = await CreateUserAsync();
        var token = NewToken(user.Id, allWorkspaces: true);
        await AddAsync(token);

        using (var scope = api.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            Assert.True((await users.DeleteAsync((await users.FindByIdAsync(user.Id.ToString()))!)).Succeeded);
        }

        Assert.Null(await ReadAsync(r => r.FindByHashAsync(token.TokenHash, Ct)));
    }

    [Fact]
    public async Task DeleteWorkspace_RemovesLinkOnly()
    {
        var user = await CreateUserAsync();
        var ws1 = await TestWorkspace.CreateAsync(api);
        var ws2 = await TestWorkspace.CreateAsync(api);
        var token = NewToken(user.Id, workspaceIds: [ws1.Id, ws2.Id]);
        await AddAsync(token);

        Assert.Equal(HttpStatusCode.NoContent, (await ws2.Client.DeleteAsync(ws1.Self, Ct)).StatusCode);

        var stored = await ReadAsync(r => r.FindByHashAsync(token.TokenHash, Ct));
        Assert.NotNull(stored);
        Assert.False(stored.AllWorkspaces);
        Assert.Equal([ws2.Id], stored.Workspaces.Select(w => w.WorkspaceId));
    }
}
