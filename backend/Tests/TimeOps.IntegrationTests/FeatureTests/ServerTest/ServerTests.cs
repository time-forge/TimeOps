using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Servers;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Servers;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using TimeOps.Provisioning.Ssh;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ServerTest.ServerRequests;

namespace TimeOps.IntegrationTests.FeatureTests.ServerTest;

public sealed class ServerTests(ServerApiFactory api) : IClassFixture<ServerApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task List_NewWorkspace_IsEmpty()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        Assert.Empty((await ApiAssert.Success<PagedResponse<ServerSummaryResponse>>(await ws.Client.GetAsync(ws.Url(ServerEndpoints.Group), Ct))).Items);
    }

    [Fact]
    public async Task List_UnknownWorkspace_ReturnsNotFound()
    {
        var client = await api.CreateSignedInClientAsync();

        await ApiAssert.Error(await client.GetAsync($"{TestWorkspace.Route}/{Guid.CreateVersion7()}{ServerEndpoints.Group}", Ct),
            HttpStatusCode.NotFound, WorkspaceErrors.Codes.NotFound);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Create_WithPassword_SavesFactsMetricsAndPinsHostKey()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();

        var server = await CreateAsync(ws, Create(host));

        Assert.Equal(ServerStatus.Ready, server.Status);
        Assert.Equal(AuthMethod.Password, server.AuthMethod);
        Assert.Equal("Ubuntu 24.04", server.Os);
        Assert.Equal("amd64", server.Arch);
        Assert.NotNull(server.Metrics);
        Assert.Equal(25.0, server.Metrics.CpuPercent, precision: 1);
        Assert.Equal(FakeSshConnector.MemoryTotalKib * 1024, server.Metrics.MemoryTotalBytes);
        Assert.Equal(FakeSshConnector.FingerprintOf(host), server.HostKey.Fingerprint);
        Assert.Equal(4, server.Facts!.CpuCores);
        Assert.Equal("27.3.1", server.Facts.DockerVersion);
        Assert.Null(server.Facts.K3sVersion);
        Assert.Single(server.MetricsHistory);
        Assert.Equal(["/", "/var/lib/rancher"], server.Metrics.Filesystems.Select(f => f.MountPoint));
        Assert.Equal("xfs", server.Metrics.Filesystems[1].FsType);
        Assert.Equal(170000000L * 1024, server.Metrics.Filesystems[1].UsedBytes);
        Assert.Equal(["sda", "sdb", "sdc"], server.Facts.Disks.Select(d => d.Name));
        Assert.Equal("ssd", server.Facts.Disks[0].Kind);
        Assert.Equal("hdd", server.Facts.Disks[1].Kind);
        Assert.Equal("/", server.Facts.Disks[0].Partitions[0].MountPoint);
        Assert.Empty(server.Facts.Disks[2].Partitions); // unmounted, unpartitioned disk is still listed
        Assert.Null(server.Facts.Disks[2].MountPoint);
        Assert.Empty(server.MetricsHistory[0].Filesystems); // history keeps "/" totals only
        Assert.Null(server.Credential.Name);
        Assert.Null(server.Credential.KeyFingerprint);

        var list = await ApiAssert.Success<PagedResponse<ServerSummaryResponse>>(await ws.Client.GetAsync(ws.Url(ServerEndpoints.Group), Ct));
        Assert.Equal(server.Id, Assert.Single(list.Items).Id);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Create_WithSshKey_StoresKeyFingerprintNeverTheSecret()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var response = await PostCreateAsync(ws, Create(NewHost(), auth: new SshKeyServerAuth(PrivateKey, null), credentialName: "deploy-key"));
        var json = await response.Content.ReadAsStringAsync(Ct);
        var server = await ApiAssert.Success<ServerDetailResponse>(response);

        Assert.Equal(AuthMethod.SshKey, server.AuthMethod);
        Assert.Equal("deploy-key", server.Credential.Name);
        Assert.Equal("ed25519", server.Credential.KeyAlgorithm);
        Assert.Equal(PrivateKeyFingerprint, server.Credential.KeyFingerprint);
        Assert.DoesNotContain("PRIVATE KEY", json, StringComparison.Ordinal);
        Assert.DoesNotContain(Password, json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_UnsupportedDistribution_IsWarning()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var server = await CreateAsync(ws, Create(NewHost("alpine")));

        Assert.Equal(ServerStatus.Warning, server.Status);
        Assert.Contains("Alpine", server.StatusReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_NameTaken_ReturnsConflict()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await CreateAsync(ws, Create(NewHost(), name: "db"));

        await ApiAssert.Error(await PostCreateAsync(ws, Create(NewHost(), name: "db")), HttpStatusCode.Conflict, ServerErrors.Codes.NameTaken);
    }

    [Fact]
    public async Task Create_CredentialNameTaken_ReturnsConflict()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await CreateAsync(ws, Create(NewHost(), credentialName: "shared"));

        await ApiAssert.Error(await PostCreateAsync(ws, Create(NewHost(), credentialName: "shared")),
            HttpStatusCode.Conflict, ServerErrors.Codes.CredentialNameTaken);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Create_WithOtherFingerprintThanPresented_ReturnsConflictAndSavesNothing()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var trusted = FakeSshConnector.FingerprintOf(host);
        api.Ssh.RotateHostKey(host); // man in the middle between test and save

        await ApiAssert.Error(await PostCreateAsync(ws, Create(host) with { TrustedHostKeyFingerprint = trusted }),
            HttpStatusCode.Conflict, ServerErrors.Codes.HostKeyMismatch);
        Assert.Empty((await ApiAssert.Success<PagedResponse<ServerSummaryResponse>>(await ws.Client.GetAsync(ws.Url(ServerEndpoints.Group), Ct))).Items);
    }

    [Fact]
    public async Task Create_Unreachable_ReturnsBadGateway()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var error = await ApiAssert.Error(await PostCreateAsync(ws, Create(NewHost("unreachable"))),
            HttpStatusCode.BadGateway, ServerErrors.Codes.ConnectionFailed);

        Assert.Contains("could not be reached", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_NotLinux_ReturnsUnsupportedOs()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await PostCreateAsync(ws, Create(NewHost("bsd"))), HttpStatusCode.BadRequest, ServerErrors.Codes.UnsupportedOs);
    }

    [Fact]
    public async Task Create_InvalidKey_ReturnsFieldError()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var error = await ApiAssert.Error(await PostCreateAsync(ws, Create(NewHost(), auth: new SshKeyServerAuth("not a key", null))),
            HttpStatusCode.BadRequest, ServerErrors.Codes.InvalidKey);

        Assert.True(error.Details!.ContainsKey(ServerErrors.PrivateKeyField));
    }

    [Fact]
    public async Task Create_InvalidInput_ReturnsFieldErrors()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var error = await ApiAssert.Error(
            await PostCreateAsync(ws, Create(NewHost()) with { Name = "", Port = 0, Auth = new PasswordServerAuth("") }),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);

        Assert.True(error.Details!.ContainsKey("name"));
        Assert.True(error.Details.ContainsKey("port"));
        Assert.True(error.Details.ContainsKey("auth.password"));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Get_FromAnotherWorkspace_ReturnsNotFound()
    {
        var owner = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(owner, Create(NewHost()));

        await ApiAssert.Error(await other.Client.GetAsync(ById(other, server.Id), Ct), HttpStatusCode.NotFound, ServerErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Update_RenameOnly_DoesNotConnect()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var server = await CreateAsync(ws, Create(host));
        var connectionsBefore = api.Ssh.Connections.Count(c => c.Host == host);

        var renamed = await ApiAssert.Success<ServerDetailResponse>(await ws.Client.PutAsJsonAsync(ById(ws, server.Id),
            new UpdateServerRequest("renamed", host, 22, Username, null, server.HostKey.Fingerprint), TestJson.Options, Ct));

        Assert.Equal("renamed", renamed.Name);
        Assert.Equal(connectionsBefore, api.Ssh.Connections.Count(c => c.Host == host));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Update_TrustNewHostKey_RepinsAndKeepsCredential()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var server = await CreateAsync(ws, Create(host));
        var rotated = api.Ssh.RotateHostKey(host);

        var updated = await ApiAssert.Success<ServerDetailResponse>(await ws.Client.PutAsJsonAsync(ById(ws, server.Id),
            new UpdateServerRequest(server.Name, host, 22, Username, null, rotated), TestJson.Options, Ct));

        Assert.Equal(rotated, updated.HostKey.Fingerprint);
        Assert.Equal(server.Credential.Id, updated.Credential.Id);
    }

    [Fact]
    public async Task Update_NewPassword_ReplacesPrivateCredential()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var server = await CreateAsync(ws, Create(host));

        var updated = await ApiAssert.Success<ServerDetailResponse>(await ws.Client.PutAsJsonAsync(ById(ws, server.Id),
            new UpdateServerRequest(server.Name, host, 22, Username, new SshKeyServerAuth(PrivateKey, null), server.HostKey.Fingerprint),
            TestJson.Options, Ct));

        Assert.Equal(AuthMethod.SshKey, updated.AuthMethod);
        Assert.Equal(server.Credential.Id, updated.Credential.Id);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Update_KeptCredentialOnAnotherHost_IsRefused()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost()));
        var otherHost = NewHost();

        await ApiAssert.Error(await ws.Client.PutAsJsonAsync(ById(ws, server.Id),
                new UpdateServerRequest(server.Name, otherHost, 22, Username, null, FakeSshConnector.FingerprintOf(otherHost)), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, ServerErrors.Codes.CredentialNeeded);
        Assert.DoesNotContain(api.Ssh.Connections, c => c.Host == otherHost);
    }

    [Fact]
    public async Task Create_SecretOverTheLimit_ReturnsValidation()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var error = await ApiAssert.Error(
            await PostCreateAsync(ws, Create(NewHost(), auth: new SshKeyServerAuth(new string('k', TimeOps.Domains.Entities.Credential.PrivateKeyMaxLength + 1), null))),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);

        Assert.True(error.Details!.ContainsKey("auth.privateKey"));
    }

    [Fact]
    public async Task Create_ConnectionDropsDuringScript_ReturnsBadGateway()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        api.Ssh.FailNextRun(host, new SshConnectException(SshFailure.Unreachable, "The connection was lost."));

        await ApiAssert.Error(await PostCreateAsync(ws, Create(host)), HttpStatusCode.BadGateway, ServerErrors.Codes.ConnectionFailed);
    }

    [Fact]
    public async Task Update_WrongPassword_ReturnsBadGateway()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var server = await CreateAsync(ws, Create(host));

        await ApiAssert.Error(await ws.Client.PutAsJsonAsync(ById(ws, server.Id),
                new UpdateServerRequest(server.Name, host, 22, Username, new PasswordServerAuth(FakeSshConnector.WrongPassword), server.HostKey.Fingerprint),
                TestJson.Options, Ct),
            HttpStatusCode.BadGateway, ServerErrors.Codes.ConnectionFailed);
    }

    [Fact]
    public async Task Delete_RemovesServerAndItsPrivateCredential()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost()));

        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync(ById(ws, server.Id), Ct)).StatusCode);

        await ApiAssert.Error(await ws.Client.GetAsync(ById(ws, server.Id), Ct), HttpStatusCode.NotFound, ServerErrors.Codes.NotFound);
        await using var scope = api.Services.CreateAsyncScope();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<ICredentialRepository>().FindAsync(ws.Id, server.Credential.Id, Ct));
    }

    [Fact]
    public async Task Delete_LastUserOfNamedCredential_KeepsItInTheLibrary()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost(), credentialName: "unused-after-delete"));

        await ws.Client.DeleteAsync(ById(ws, server.Id), Ct);

        // A named credential belongs to the credential library: it outlives its servers.
        await using var scope = api.Services.CreateAsyncScope();
        Assert.NotNull(await scope.ServiceProvider.GetRequiredService<ICredentialRepository>().FindAsync(ws.Id, server.Credential.Id, Ct));
    }

    [Fact]
    public async Task Delete_CredentialStillUsedByAnotherServer_IsKept()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var first = await CreateAsync(ws, Create(NewHost(), credentialName: "shared-key"));
        var second = await CreateAsync(ws, Create(NewHost()));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            // No API picks an existing credential yet: point the second server at the first one's directly.
            var repo = scope.ServiceProvider.GetRequiredService<IServerRepository>();
            var entity = (await repo.FindAsync(ws.Id, second.Id, Ct))!;
            entity.UpdateConnection(entity.Host, entity.Port, entity.Username, first.Credential.Id, DateTime.UtcNow);
            await repo.SaveChangesAsync(Ct);
        }

        await ws.Client.DeleteAsync(ById(ws, first.Id), Ct);

        await using var check = api.Services.CreateAsyncScope();
        Assert.NotNull(await check.ServiceProvider.GetRequiredService<ICredentialRepository>().FindAsync(ws.Id, first.Credential.Id, Ct));
        await ApiAssert.Success<ServerDetailResponse>(await ws.Client.GetAsync(ById(ws, second.Id), Ct));
    }

    [Fact]
    public async Task UiSettings_ReturnsRefreshInterval()
    {
        var client = await api.CreateSignedInClientAsync();

        var settings = await ApiAssert.Success<UiSettingsResponse>(
            await client.GetAsync(TimeOps.Api.ApiRoutes.Prefix + SettingsEndpoints.Group + SettingsEndpoints.Ui, Ct));

        Assert.Equal(MonitoringOptions.DefaultSampleIntervalSeconds, settings.ServerMetricsRefreshSeconds);
    }
}
