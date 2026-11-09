using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Extensions;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.AuthTest;

public sealed class RoleSeedTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Startup_SeedsFourRoles_Idempotent()
    {
        _ = api.Server; // start the host (runs migrations + seeding)

        await AssertRolesAsync();

        await api.Services.InitializeTimeOpsDatabaseAsync(Ct);

        await AssertRolesAsync();
    }

    private async Task AssertRolesAsync()
    {
        await using var scope = api.Services.CreateAsyncScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<Role>>();

        foreach (var role in Roles.All)
            Assert.True(await roles.RoleExistsAsync(role), $"Role '{role}' was not seeded.");
        Assert.Equal(Roles.All.Count, await roles.Roles.CountAsync(Ct));
    }
}
