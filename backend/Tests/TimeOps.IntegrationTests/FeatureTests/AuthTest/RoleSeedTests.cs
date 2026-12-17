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

[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class RoleSeedTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    /// <summary>Global roles of older versions: "dev" was dropped, "admin" and "user" became workspace roles (new rows, no grants).</summary>
    private static readonly string[] RemovedRoles = ["dev", "admin", "user"];
    private static readonly string[] FixedRoles = [.. Roles.All.Concat(WorkspaceRoles.All).Order()];
    private const string FirstRemovalMigration = "_RemoveDevRole";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Startup_SeedsFixedRoles_Idempotent()
    {
        _ = api.Server; // start the host (runs migrations + seeding)

        await AssertRolesAsync();

        await api.Services.InitializeTimeOpsDatabaseAsync(Ct);

        await AssertRolesAsync();
    }

    /// <summary>Seeding only adds roles, so a database from before the removal needs the migrations.</summary>
    [Fact]
    public async Task Upgrade_RemovesOldGrants_KeepsSystemAdmin()
    {
        await using var old = new TimeOpsApiFactory();
        await old.CreateSignedInClientAsync();

        await using (var scope = old.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var before = db.Database.GetMigrations().TakeWhile(m => !m.EndsWith(FirstRemovalMigration, StringComparison.Ordinal)).Last();
            await db.GetService<IMigrator>().MigrateAsync(before, cancellationToken: Ct);

            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<Role>>();
            // Not through UserManager: it reads and writes every column of today's users, also those added since.
            var adminId = await db.Users.Where(u => u.Email == TimeOpsApiFactory.AdminEmail).Select(u => u.Id).SingleAsync(Ct);
            foreach (var role in RemovedRoles)
            {
                if (!await roles.RoleExistsAsync(role)) Assert.True((await roles.CreateAsync(new Role(role))).Succeeded);
                db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = adminId, RoleId = (await roles.FindByNameAsync(role))!.Id });
            }
            await db.SaveChangesAsync(Ct);
        }

        await old.Services.InitializeTimeOpsDatabaseAsync(Ct);

        await using (var scope = old.Services.CreateAsyncScope())
        {
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<Role>>();
            Assert.Equal(FixedRoles, (await roles.Roles.Select(r => r.Name!).ToListAsync(Ct)).Order());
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

        Assert.Equal(FixedRoles, (await roles.Roles.Select(r => r.Name!).ToListAsync(Ct)).Order());
    }
}
