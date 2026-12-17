using System.Net;
using TimeOps.Application.Features.Servers;
using TimeOps.Contracts.Servers;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using TimeOps.Provisioning.Ssh;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ServerTest.ServerRequests;

namespace TimeOps.IntegrationTests.FeatureTests.ServerTest;

public sealed class TestConnectionTests(ServerApiFactory api) : IClassFixture<ServerApiFactory>
{
    private static TestConnectionRequest Request(string host, ServerAuth? auth = null, Guid? serverId = null) =>
        new(serverId, host, 22, Username, auth ?? new PasswordServerAuth(Password));

    private async Task<TestConnectionResponse> TestOkAsync(TestWorkspace ws, TestConnectionRequest request) =>
        await ApiAssert.Success<TestConnectionResponse>(await TestAsync(ws, request));

    [Fact]
    public async Task Test_Ok_ReturnsHostKeyAndFacts()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();

        var result = await TestOkAsync(ws, Request(host));

        Assert.True(result.Ok);
        Assert.Null(result.Failure);
        Assert.Equal(FakeSshConnector.FingerprintOf(host), result.HostKey!.Fingerprint);
        Assert.Equal(FakeSshConnector.HostKeyAlgorithm, result.HostKey.Algorithm);
        Assert.Equal("Ubuntu", result.Facts!.Os);
        Assert.NotNull(result.LatencyMs);
    }

    [Theory]
    [InlineData("unreachable", ConnectionFailure.Unreachable)]
    [InlineData("timeout", ConnectionFailure.Timeout)]
    [InlineData("bsd", ConnectionFailure.UnsupportedOs)]
    public async Task Test_Failure_IsAResultNotAnError(string prefix, ConnectionFailure failure)
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var result = await TestOkAsync(ws, Request(NewHost(prefix)));

        Assert.False(result.Ok);
        Assert.Equal(failure, result.Failure);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
    }

    [Fact]
    public async Task Test_WrongPassword_IsAuthFailedWithHostKey()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var result = await TestOkAsync(ws, Request(NewHost(), new PasswordServerAuth(FakeSshConnector.WrongPassword)));

        Assert.Equal(ConnectionFailure.AuthFailed, result.Failure);
        Assert.NotNull(result.HostKey);
    }

    [Fact]
    public async Task Test_InvalidKey_ReturnsFieldError() =>
        await ApiAssert.Error(
            await TestAsync(await TestWorkspace.CreateAsync(api), Request(NewHost(), new SshKeyServerAuth("garbage", null))),
            HttpStatusCode.BadRequest, ServerErrors.Codes.InvalidKey);

    [Fact]
    public async Task Test_ExistingServerWithStoredCredential_Works()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var server = await CreateAsync(ws, Create(host));

        var result = await TestOkAsync(ws, Request(host, auth: null, serverId: server.Id) with { Auth = null });

        Assert.True(result.Ok);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Test_StoredCredentialWhenKeyChanged_RequiresPinnedKeyBeforeAuthenticating()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var server = await CreateAsync(ws, Create(host));
        var rotated = api.Ssh.RotateHostKey(host);

        var result = await TestOkAsync(ws, Request(host, serverId: server.Id) with { Auth = null });

        Assert.False(result.Ok);
        Assert.Equal(ConnectionFailure.HostKeyChanged, result.Failure);
        Assert.Equal(rotated, result.HostKey!.Fingerprint);
        // The stored secret is only offered to the pinned key (the check happens before authentication).
        Assert.Equal(server.HostKey.Fingerprint, api.Ssh.Attempts.Last(a => a.Target.Host == host).ExpectedFingerprint);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Test_StoredCredentialOnAnotherHost_IsRefused()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost()));
        var otherHost = NewHost();

        var error = await ApiAssert.Error(await TestAsync(ws, Request(otherHost, serverId: server.Id) with { Auth = null }),
            HttpStatusCode.BadRequest, ServerErrors.Codes.CredentialNeeded);

        Assert.False(string.IsNullOrWhiteSpace(error.Message));
        Assert.DoesNotContain(api.Ssh.Connections, c => c.Host == otherHost);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Test_NewCredentialWhenKeyChanged_IsOkAndFlagsTheChange()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var server = await CreateAsync(ws, Create(host));
        var rotated = api.Ssh.RotateHostKey(host);

        var result = await TestOkAsync(ws, Request(host, serverId: server.Id));

        Assert.True(result.Ok);
        Assert.True(result.HostKeyChanged);
        Assert.Equal(rotated, result.HostKey!.Fingerprint);
    }

    [Fact]
    public async Task Test_ConnectionDropsDuringScript_IsAResult()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        api.Ssh.FailNextRun(host, new SshConnectException(SshFailure.Unreachable, "The connection was lost."));

        var result = await TestOkAsync(ws, Request(host));

        Assert.False(result.Ok);
        Assert.Equal(ConnectionFailure.Unreachable, result.Failure);
    }

    [Fact]
    public async Task Test_WithoutAuthOrServer_ReturnsValidation() =>
        await ApiAssert.Error(
            await TestAsync(await TestWorkspace.CreateAsync(api), Request(NewHost()) with { Auth = null }),
            HttpStatusCode.BadRequest, TimeOps.Application.Common.CommonErrors.Codes.ValidationFailed);
}
