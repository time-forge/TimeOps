using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Services;
using TimeOps.Contracts.Credentials;
using TimeOps.Contracts.Servers;
using TimeOps.Contracts.SourceRepositories;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.CredentialTest.CredentialRequests;

namespace TimeOps.IntegrationTests.FeatureTests.CredentialTest;

/// <summary>Who created, changed, deleted or used a credential, and server changes: traced, never with a secret.</summary>
public sealed class CredentialAuditTests(ServerApiFactory api) : IClassFixture<ServerApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<List<AuditEvent>> EventsAsync(TestWorkspace ws, string action)
    {
        using var scope = api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<AuditEvent>().AsNoTracking()
            .Where(e => e.WorkspaceId == ws.Id && e.Action == action).OrderBy(e => e.OccurredAt).ToListAsync(Ct);
    }

    private static void NoSecrets(IEnumerable<AuditEvent> events)
    {
        foreach (var e in events)
        {
            Assert.DoesNotContain(Token, e.Details ?? "", StringComparison.Ordinal);
            Assert.DoesNotContain(Password, e.Details ?? "", StringComparison.Ordinal);
            Assert.DoesNotContain(ServerRequests.Password, e.Details ?? "", StringComparison.Ordinal);
        }
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task CreateUpdateDelete_AreAudited_WithChangedFields_NoSecret()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var credential = await CreateAsync(ws, TokenRequest("github"));
        await ws.Client.PutAsJsonAsync(ById(ws, credential.Id), new UpdateCredentialRequest("ci bot", null, null, null, null, null),
            TestJson.Options, Ct);
        await ws.Client.PutAsJsonAsync(ById(ws, credential.Id), new UpdateCredentialRequest("ci bot", null, null, "ghp_rotated", null, null),
            TestJson.Options, Ct);
        await ws.Client.DeleteAsync(ById(ws, credential.Id), Ct);

        var created = Assert.Single(await EventsAsync(ws, AuditActions.CredentialCreate));
        Assert.Equal(credential.Id.ToString(), created.TargetKey);
        Assert.Contains("\"library\"", created.Details, StringComparison.Ordinal);
        var updates = await EventsAsync(ws, AuditActions.CredentialUpdate);
        Assert.Equal(2, updates.Count);
        Assert.Contains("[\"description\"]", updates[0].Details, StringComparison.Ordinal);
        Assert.Contains("\"secret\"", updates[1].Details, StringComparison.Ordinal);
        Assert.Single(await EventsAsync(ws, AuditActions.CredentialDelete));
        Assert.All(updates, e => Assert.Equal(TimeOpsApiFactory.AdminEmail, e.ActorName));
        NoSecrets([created, .. updates]);
    }

    [Fact]
    public async Task RepositoryTestConnection_WithCredential_RecordsUseWithDestination()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var credential = await CreateAsync(ws, TokenRequest("github"));

        await ws.Client.PostAsJsonAsync(ws.Url(SourceRepositoryEndpoints.Group + "/test"),
            new TestSourceConnectionRequest("https://elsewhere.example/org/repo.git", credential.Id, null), TestJson.Options, Ct);

        var used = Assert.Single(await EventsAsync(ws, AuditActions.CredentialUse));
        Assert.Equal(credential.Id.ToString(), used.TargetKey);
        Assert.Contains("https://elsewhere.example/org/repo", used.Details, StringComparison.Ordinal);
        Assert.Contains("repository_test", used.Details, StringComparison.Ordinal);
        NoSecrets([used]);
    }

    [Fact]
    public async Task ServerTest_WithSavedCredential_RecordsUseWithHost()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var credential = await CreateAsync(ws, UsernamePasswordRequest("root-login"));
        var host = ServerRequests.NewHost();

        await ServerRequests.TestAsync(ws, new TestConnectionRequest(null, host, 22, ServerRequests.Username,
            new SavedCredentialServerAuth(credential.Id)));

        var used = Assert.Single(await EventsAsync(ws, AuditActions.CredentialUse));
        Assert.Contains($"{host}:22", used.Details, StringComparison.Ordinal);
        NoSecrets([used]);
    }

    [Fact]
    public async Task Server_CreateWithReusableCredential_UpdateAndDelete_AreAudited()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost(), credentialName: "from-form"));
        var other = await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost()));

        Assert.Equal(2, (await EventsAsync(ws, AuditActions.ServerCreate)).Count);
        var fromForm = Assert.Single(await EventsAsync(ws, AuditActions.CredentialCreate));
        Assert.Equal(server.Credential.Id.ToString(), fromForm.TargetKey);
        Assert.Contains("server_form", fromForm.Details, StringComparison.Ordinal);

        await ws.Client.PutAsJsonAsync(ServerRequests.ById(ws, server.Id),
            new UpdateServerRequest("renamed", server.Host, server.Port, server.Username, null, server.HostKey.Fingerprint), TestJson.Options, Ct);
        var updated = Assert.Single(await EventsAsync(ws, AuditActions.ServerUpdate));
        Assert.Equal("renamed", updated.TargetName);
        Assert.Contains("\"credentialChanged\":false", updated.Details, StringComparison.Ordinal);

        await ws.Client.DeleteAsync(ServerRequests.ById(ws, other.Id), Ct);
        var deleted = Assert.Single(await EventsAsync(ws, AuditActions.ServerDelete));
        // Its private credential went with it.
        Assert.Contains($"\"credentialDeleted\":\"{other.Credential.Id}\"", deleted.Details, StringComparison.Ordinal);
        NoSecrets([.. await EventsAsync(ws, AuditActions.ServerCreate), updated, deleted]);
    }

    [Fact]
    public async Task Move_IsAuditedAsSystem()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var repository = await ApiAssert.Success<SourceRepositoryResponse>(await ws.Client.PostAsJsonAsync(ws.Url(SourceRepositoryEndpoints.Group),
            new CreateSourceRepositoryRequest("legacy", "https://github.com/org/legacy", null, null), TestJson.Options, Ct));
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var secrets = scope.ServiceProvider.GetRequiredService<ISecretProtector>();
            var row = await db.Set<SourceRepository>().SingleAsync(r => r.Id == repository.Id, Ct);
            db.Entry(row).Property(nameof(SourceRepository.LegacyAuthType)).CurrentValue = SourceAuthType.Token;
            db.Entry(row).Property(nameof(SourceRepository.LegacyTokenCiphertext)).CurrentValue =
                secrets.Encrypt(Token, new SecretScope(ws.Id, SecretPurposes.SourceToken));
            await db.SaveChangesAsync(Ct);
        }

        using (var scope = api.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ICredentialMoveService>().MoveLegacyTokensAsync(Ct);

        var created = Assert.Single(await EventsAsync(ws, AuditActions.CredentialCreate));
        Assert.Equal(AuditEvent.SystemActor, created.ActorName);
        Assert.Contains("migration", created.Details, StringComparison.Ordinal);
        Assert.Contains(repository.Id.ToString(), created.Details, StringComparison.Ordinal);
        NoSecrets([created]);
    }
}
