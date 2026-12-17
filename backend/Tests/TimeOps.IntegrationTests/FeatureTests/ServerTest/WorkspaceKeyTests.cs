using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Contracts.Servers;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ServerTest.ServerRequests;

namespace TimeOps.IntegrationTests.FeatureTests.ServerTest;

/// <summary>"TimeOps key": one generated ed25519 key per workspace; the user installs its public key on servers.</summary>
public sealed class WorkspaceKeyTests(ServerApiFactory api) : IClassFixture<ServerApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly ServerAuth WorkspaceKey = new WorkspaceKeyServerAuth();

    private static async Task<WorkspaceSshKeyResponse> GetKeyAsync(TestWorkspace ws) =>
        await ApiAssert.Success<WorkspaceSshKeyResponse>(await ws.Client.GetAsync(ws.Url(ServerEndpoints.Group + ServerEndpoints.SshKey), Ct));

    [Fact]
    public async Task Get_CreatesOnceAndReturnsTheSameKey()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var first = await GetKeyAsync(ws);
        var second = await GetKeyAsync(ws);

        Assert.Equal(first.Fingerprint, second.Fingerprint);
        Assert.Equal("ed25519", first.Algorithm);
        Assert.StartsWith("ssh-ed25519 ", first.PublicKey, StringComparison.Ordinal);
        Assert.Contains(first.PublicKey, first.InstallCommand, StringComparison.Ordinal);
        Assert.Contains("mkdir -p ~/.ssh", first.InstallCommand, StringComparison.Ordinal);
        Assert.Contains("chmod 600 ~/.ssh/authorized_keys", first.InstallCommand, StringComparison.Ordinal);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Get_EachWorkspaceHasItsOwnKey()
    {
        var a = await GetKeyAsync(await TestWorkspace.CreateAsync(api));
        var b = await GetKeyAsync(await TestWorkspace.CreateAsync(api));

        Assert.NotEqual(a.Fingerprint, b.Fingerprint);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Get_NeverReturnsThePrivateKey()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var json = await (await ws.Client.GetAsync(ws.Url(ServerEndpoints.Group + ServerEndpoints.SshKey), Ct)).Content.ReadAsStringAsync(Ct);

        Assert.DoesNotContain("PRIVATE KEY", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TestConnection_WithWorkspaceKey_Works()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var result = await ApiAssert.Success<TestConnectionResponse>(
            await TestAsync(ws, new TestConnectionRequest(null, NewHost(), 22, Username, WorkspaceKey)));

        Assert.True(result.Ok);
    }

    [Fact]
    public async Task Create_WithWorkspaceKey_UsesTheSharedKey_AndDeleteKeepsIt()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var key = await GetKeyAsync(ws);

        var one = await CreateAsync(ws, Create(NewHost(), auth: WorkspaceKey));
        var two = await CreateAsync(ws, Create(NewHost(), auth: WorkspaceKey, credentialName: "ignored"));

        Assert.Equal(AuthMethod.WorkspaceKey, one.AuthMethod);
        Assert.Equal(key.Fingerprint, one.Credential.KeyFingerprint);
        Assert.Equal(one.Credential.Id, two.Credential.Id);

        await ws.Client.DeleteAsync(ById(ws, one.Id), Ct);
        await ws.Client.DeleteAsync(ById(ws, two.Id), Ct);

        Assert.Equal(key.Fingerprint, (await GetKeyAsync(ws)).Fingerprint); // never deleted with servers
    }

    [Fact]
    public async Task Update_SwitchFromPasswordToWorkspaceKey_DeletesTheUnusedPrivateCredential()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var server = await CreateAsync(ws, Create(host));

        var updated = await ApiAssert.Success<ServerDetailResponse>(await ws.Client.PutAsJsonAsync(ById(ws, server.Id),
            new UpdateServerRequest(server.Name, host, 22, Username, WorkspaceKey, server.HostKey.Fingerprint), TestJson.Options, Ct));

        Assert.Equal(AuthMethod.WorkspaceKey, updated.AuthMethod);
        await using var scope = api.Services.CreateAsyncScope();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<ICredentialRepository>().FindAsync(ws.Id, server.Credential.Id, Ct));
    }

    [Fact]
    public async Task Get_UnknownWorkspace_ReturnsNotFound()
    {
        var client = await api.CreateSignedInClientAsync();

        var response = await client.GetAsync($"{TestWorkspace.Route}/{Guid.CreateVersion7()}{ServerEndpoints.Group}{ServerEndpoints.SshKey}", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
