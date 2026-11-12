using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SecretStoreTest;

public sealed class WorkspaceSecretRepositoryTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTime Now = new(2026, 11, 11, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task WorkspaceSecret_RoundTrips_NameUniquePerWorkspace()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        Guid id;
        using (var scope = api.Services.CreateScope())
        {
            var secrets = scope.ServiceProvider.GetRequiredService<IWorkspaceSecretRepository>();
            var secret = new WorkspaceSecret(ws.Id, "DB_PASSWORD", " main db ", "dp1:x", "tester", Now);
            secret.SetValue("dp1:y", "tester", Now);
            await secrets.AddAsync(secret, Ct);
            await secrets.AddAsync(new WorkspaceSecret(other.Id, "DB_PASSWORD", null, "dp1:z", "tester", Now), Ct);
            await secrets.SaveChangesAsync(Ct);
            id = secret.Id;
        }

        using (var scope = api.Services.CreateScope())
        {
            var secrets = scope.ServiceProvider.GetRequiredService<IWorkspaceSecretRepository>();
            var stored = await secrets.FindAsync(ws.Id, id, Ct);
            Assert.Equal(("DB_PASSWORD", "main db", "dp1:y", 2), (stored!.Name, stored.Description, stored.ValueCiphertext, stored.Version));
            Assert.Null(await secrets.FindAsync(other.Id, id, Ct));
            Assert.Equal(["DB_PASSWORD"], (await secrets.ListInGroupsAsync(ws.Id, [ws.Id], ["DB_PASSWORD", "NOPE"], Ct)).Select(s => s.Name));

            await secrets.AddAsync(new WorkspaceSecret(ws.Id, "DB_PASSWORD", null, "dp1:dup", "tester", Now), Ct);
            await Assert.ThrowsAsync<DbUpdateException>(() => secrets.SaveChangesAsync(Ct));
        }
    }
}
