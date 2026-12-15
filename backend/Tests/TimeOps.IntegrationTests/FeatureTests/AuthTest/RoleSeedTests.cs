using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Contexts;
using TimeOps.Infra.Extensions;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.AuthTest;

public sealed class RoleSeedTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private const string RemovedRole = "dev";
    private const string RemovalMigration = "_RemoveDevRole";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Startup_SeedsFixedRoles_Idempotent()
    {
        _ = api.Server; // start the host (runs migrations + seeding)

        await AssertRolesAsync();

        await api.Services.InitializeTimeOpsDatabaseAsync(Ct);

        await AssertRolesAsync();
    }

    /// <summary>Seeding only adds roles, so a database from before the removal needs the migration.</summary>
    [Fact]
    public async Task Upgrade_RemovesDevRole_KeepsTheUsersOtherRoles()
    {
        await using var old = new TimeOpsApiFactory();
        await old.CreateSignedInClientAsync();

        await using (var scope = old.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var before = db.Database.GetMigrations().TakeWhile(m => !m.EndsWith(RemovalMigration, StringComparison.Ordinal)).Last();
            await db.GetService<IMigrator>().MigrateAsync(before, cancellationToken: Ct);

            Assert.True((await scope.ServiceProvider.GetRequiredService<RoleManager<Role>>().CreateAsync(new Role(RemovedRole))).Succeeded);
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var admin = await users.FindByEmailAsync(TimeOpsApiFactory.AdminEmail);
            Assert.True((await users.AddToRoleAsync(admin!, RemovedRole)).Succeeded);
        }

        await old.Services.InitializeTimeOpsDatabaseAsync(Ct);

        await using (var scope = old.Services.CreateAsyncScope())
        {
            Assert.False(await scope.ServiceProvider.GetRequiredService<RoleManager<Role>>().RoleExistsAsync(RemovedRole));
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var admin = await users.FindByEmailAsync(TimeOpsApiFactory.AdminEmail);
            Assert.Equal([Roles.SystemAdmin], await users.GetRolesAsync(admin!));
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<AppDbContext>().UserRoles.CountAsync(Ct));
        }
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
