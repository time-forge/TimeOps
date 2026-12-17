using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Application.Features.Auth;
using TimeOps.Contracts.ApiTokens;
using TimeOps.Contracts.Auth;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ApiTokenTest.ApiTokenRequests;

namespace TimeOps.IntegrationTests.FeatureTests.ApiTokenTest;

/// <summary>A password reset means "the account may be compromised": every token of that user is revoked.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class ApiTokenResetTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private const string NewPassword = "N3w-Passw0rd!";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task ResetAsync(string email)
    {
        using var scope = api.Services.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<IAccountRecoveryService>()
            .ResetPasswordAsync(new ResetPasswordRequest(email, NewPassword), Ct);
        Assert.True(result.IsSuccess);
    }

    private async Task<int> RevokeAllAuditCountAsync(Guid userId)
    {
        using var scope = api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<AuditEvent>().AsNoTracking()
            .CountAsync(e => e.Action == AuditActions.ApiTokenRevokeAll && e.TargetKey == userId.ToString(), Ct);
    }

    [Fact]
    public async Task ResetPassword_RevokesAllTokensOfThatUserOnly()
    {
        var (user, client) = await CreateSignedInUserAsync(api);
        var (_, other) = await CreateSignedInUserAsync(api);
        await CreateAsync(client, Request(allWorkspaces: true));
        await CreateAsync(client, Request(allWorkspaces: true));
        var otherToken = await CreateAsync(other, Request(allWorkspaces: true));

        await ResetAsync(user.Email!);

        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.All(await db.Set<ApiToken>().AsNoTracking().Where(t => t.UserId == user.Id).ToListAsync(Ct), t => Assert.NotNull(t.RevokedAt));
        }
        Assert.Equal(ApiTokenStatus.Active, (await ListMineAsync(other)).Single(t => t.Id == otherToken.Token.Id).Status);
        Assert.Equal(1, await RevokeAllAuditCountAsync(user.Id));
    }

    [Fact]
    public async Task ResetPassword_NoTokens_NoRevokeAllAudit()
    {
        var (user, _) = await CreateSignedInUserAsync(api);

        await ResetAsync(user.Email!);

        Assert.Equal(0, await RevokeAllAuditCountAsync(user.Id));
    }
}
