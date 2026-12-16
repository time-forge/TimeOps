using Microsoft.Extensions.DependencyInjection;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.WorkspaceAccess;

/// <summary>Extra grants of the role <c>user</c>. Installation-wide: only with a factory of the test's own.</summary>
internal static class Grants
{
    public static async Task AddAsync(TimeOpsApiFactory own, params string[] permissions)
    {
        using var scope = own.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.AddRange(permissions.Select(p => new RolePermission(WorkspaceRoles.UserId, p)));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
}
