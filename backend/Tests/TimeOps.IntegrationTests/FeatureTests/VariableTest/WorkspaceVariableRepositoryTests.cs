using System.Data.Common;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Configurations;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using App = TimeOps.Domains.Entities.App;
using AppSourceType = TimeOps.Domains.Entities.AppSourceType;

namespace TimeOps.IntegrationTests.FeatureTests.VariableTest;

public sealed class WorkspaceVariableRepositoryTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTime Now = new(2026, 12, 20, 8, 0, 0, DateTimeKind.Utc);

    private static WorkspaceVariable Variable(Guid workspaceId, Guid groupId, string name = "API_URL", string value = "https://a.example.com") =>
        new(workspaceId, groupId, name, null, value, "tester", Now);

    private async Task<T> InScopeAsync<T>(Func<IServiceProvider, Task<T>> use)
    {
        using var scope = api.Services.CreateScope();
        return await use(scope.ServiceProvider);
    }

    private Task<Guid> AddAsync(WorkspaceVariable variable) => InScopeAsync(async services =>
    {
        var variables = services.GetRequiredService<IWorkspaceVariableRepository>();
        await variables.AddAsync(variable, Ct);
        await variables.SaveChangesAsync(Ct);
        return variable.Id;
    });

    private Task<Guid> AddGroupAsync(Guid workspaceId, string name) => InScopeAsync(async services =>
    {
        var groups = services.GetRequiredService<ISecretGroupRepository>();
        var group = new SecretGroup(workspaceId, name, null, [], "tester", Now);
        await groups.AddAsync(group, Ct);
        await groups.SaveChangesAsync(Ct);
        return group.Id;
    });

    [Fact]
    public async Task SameNameInTwoGroups_Allowed_InOneGroup_Refused()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var prod = await AddGroupAsync(ws.Id, "prod");
        await AddAsync(Variable(ws.Id, ws.Id));
        await AddAsync(Variable(ws.Id, prod, value: "https://prod.example.com"));

        await Assert.ThrowsAsync<DbUpdateException>(() => AddAsync(Variable(ws.Id, prod)));

        await InScopeAsync(async services =>
        {
            var variables = services.GetRequiredService<IWorkspaceVariableRepository>();
            Assert.Equal("https://prod.example.com", (await variables.FindByNameAsync(ws.Id, prod, "API_URL", Ct))!.Value);
            Assert.Equal(2, (await variables.ListAsync(ws.Id, Ct)).Count);
            Assert.Equal([prod], (await variables.ListByGroupsAsync(ws.Id, [prod], Ct)).Select(v => v.GroupId));
            Assert.Equal(2, (await variables.ListInGroupsAsync(ws.Id, [ws.Id, prod], ["API_URL", "NOPE"], Ct)).Count);
            var counts = await variables.CountByGroupAsync(ws.Id, Ct);
            Assert.Equal((1, 1), (counts[ws.Id], counts[prod]));
            return true;
        });
    }

    [Fact]
    public async Task VariableAndSecret_SameNameSameGroup_Allowed()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await AddSecretAsync(ws.Id, "API_URL");

        Assert.NotEqual(Guid.Empty, await AddAsync(Variable(ws.Id, ws.Id)));
    }

    private Task<Guid> AddSecretAsync(Guid workspaceId, string name) => InScopeAsync(async services =>
    {
        var secrets = services.GetRequiredService<IWorkspaceSecretRepository>();
        var secret = new WorkspaceSecret(workspaceId, name, null, "dp1:x", "tester", Now);
        await secrets.AddAsync(secret, Ct);
        await secrets.SaveChangesAsync(Ct);
        return secret.Id;
    });

    [Fact]
    public async Task OtherWorkspace_NotFound()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var id = await AddAsync(Variable(ws.Id, ws.Id));

        await InScopeAsync(async services =>
        {
            var variables = services.GetRequiredService<IWorkspaceVariableRepository>();
            Assert.NotNull(await variables.FindAsync(ws.Id, id, Ct));
            Assert.Null(await variables.FindAsync(other.Id, id, Ct));
            Assert.Null(await variables.FindByNameAsync(other.Id, ws.Id, "API_URL", Ct));
            Assert.Empty(await variables.ListAsync(other.Id, Ct));
            Assert.Empty(await variables.ListByGroupsAsync(other.Id, [ws.Id], Ct));
            Assert.Empty(await variables.ListInGroupsAsync(other.Id, [ws.Id], ["API_URL"], Ct));
            return true;
        });
    }

    [Fact]
    public async Task ListUsingVariable_MatchesWholeName_InSourceAndRendered_OfTheWorkspace()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.CreateAsync(ws, "c-" + Guid.NewGuid().ToString("N")[..8]);
        await InScopeAsync(async services =>
        {
            var apps = services.GetRequiredService<IAppRepository>();
            foreach (var (name, source, rendered) in new[] { ("source", "API_URL", "OTHER"), ("rendered", "OTHER", "API_URL"), ("longer", "API_URL_V2", "MY_API_URL") })
            {
                var app = new App(ws.Id, cluster.Id, name, "apps", AppSourceType.HelmRepo, "https://charts.example.com", "web", "1.0.0", null, null,
                    false, false, App.DefaultTimeoutSeconds, "tester", Now);
                app.SetVariableRefs([source]);
                app.RecordRenderedVariableRefs([rendered]);
                await apps.AddAsync(app, Ct);
            }
            await apps.SaveChangesAsync(Ct);

            Assert.Equal(["rendered", "source"], (await apps.ListUsingVariableAsync(ws.Id, "API_URL", Ct)).Select(a => a.Name));
            Assert.Equal(["API_URL", "OTHER"], (await apps.ListUsingVariableAsync(ws.Id, "API_URL", Ct))[0].VariableRefs());
            Assert.Empty(await apps.ListUsingVariableAsync(other.Id, "API_URL", Ct));
            Assert.Empty(await apps.ListUsingSecretAsync(ws.Id, "API_URL", Ct));
            return true;
        });
    }

    [Fact]
    public async Task ApplyItem_BothOrNeitherSource_Refused()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var variableId = await AddAsync(Variable(ws.Id, ws.Id));
        var secretId = await AddSecretAsync(ws.Id, "DB_PASSWORD");
        var itemId = await AddItemAsync(ws.Id, variableId);

        await InScopeAsync(async services =>
        {
            var database = services.GetRequiredService<AppDbContext>().Database;
            var both = await Assert.ThrowsAnyAsync<DbException>(() =>
                database.ExecuteSqlAsync($"UPDATE secret_apply_items SET secret_id = {secretId} WHERE id = {itemId}", Ct));
            var neither = await Assert.ThrowsAnyAsync<DbException>(() =>
                database.ExecuteSqlAsync($"UPDATE secret_apply_items SET variable_id = NULL WHERE id = {itemId}", Ct));
            Assert.Contains(SecretApplyItemConfiguration.OneSourceConstraint, both.Message);
            Assert.Contains(SecretApplyItemConfiguration.OneSourceConstraint, neither.Message);
            return true;
        });
    }

    private Task<Guid> AddItemAsync(Guid workspaceId, Guid variableId) => InScopeAsync(async services =>
    {
        var secrets = services.GetRequiredService<IWorkspaceSecretRepository>();
        var item = SecretApplyItem.ForVariable(workspaceId, variableId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 0, "tester", Now);
        item.Skip("test"); // never picked up by the sequencer
        secrets.AddApplyItem(item);
        await secrets.SaveChangesAsync(Ct);
        return item.Id;
    });

    [Fact]
    public async Task DeletingVariable_RemovesItsApplyItems()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var variableId = await AddAsync(Variable(ws.Id, ws.Id));
        var itemId = await AddItemAsync(ws.Id, variableId);

        await InScopeAsync(async services =>
        {
            var variables = services.GetRequiredService<IWorkspaceVariableRepository>();
            variables.Delete((await variables.FindAsync(ws.Id, variableId, Ct))!);
            await variables.SaveChangesAsync(Ct);
            Assert.Null(await services.GetRequiredService<IWorkspaceSecretRepository>().FindApplyItemAsync(ws.Id, itemId, Ct));
            return true;
        });
    }

    [Fact]
    public async Task DeletingWorkspace_RemovesVariables()
    {
        var keep = await TestWorkspace.CreateAsync(api); // never the last workspace
        var ws = await TestWorkspace.CreateAsync(api);
        var prod = await AddGroupAsync(ws.Id, "prod");
        await AddItemAsync(ws.Id, await AddAsync(Variable(ws.Id, prod)));

        Assert.Equal(HttpStatusCode.NoContent, (await keep.Client.DeleteAsync($"/api/v1/workspaces/{ws.Id}", Ct)).StatusCode);

        await InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<AppDbContext>();
            Assert.False(await db.Set<WorkspaceVariable>().AnyAsync(v => v.WorkspaceId == ws.Id, Ct));
            Assert.False(await db.Set<SecretApplyItem>().AnyAsync(i => i.WorkspaceId == ws.Id, Ct));
            return true;
        });
    }
}
