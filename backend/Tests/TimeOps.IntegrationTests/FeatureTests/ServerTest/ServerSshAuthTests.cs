using Microsoft.Extensions.DependencyInjection;
using TimeOps.Contracts.Servers;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Services.Servers;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.Provisioning.Ssh;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.ServerTest;

/// <summary>How a login of a request becomes an SSH login and a stored secret (<see cref="ServerSsh"/>).</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class ServerSshAuthTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private static readonly ServerAuth Unresolved = new SavedCredentialServerAuth(Guid.NewGuid());

    private ServerSsh Ssh()
    {
        _ = api.Server;
        return api.Services.CreateScope().ServiceProvider.GetRequiredService<ServerSsh>();
    }

    [Fact]
    public void ToSshAuth_BlankPassphrase_IsNone()
    {
        Assert.Equal(new PasswordAuth("secret"), ServerSsh.ToSshAuth(new PasswordServerAuth("secret")));
        Assert.Equal(new PrivateKeyAuth("key", null), ServerSsh.ToSshAuth(new SshKeyServerAuth("key", "")));
        Assert.Equal(new PrivateKeyAuth("key", "pass"), ServerSsh.ToSshAuth(new SshKeyServerAuth("key", "pass")));
    }

    /// <summary>A saved credential is looked up before: here it has no secret, so using it as a login must fail.</summary>
    [Fact]
    public void UnresolvedLogin_IsRefused_NeverStoredEmpty()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ServerSsh.ToSshAuth(Unresolved));
        Assert.Throws<ArgumentOutOfRangeException>(() => Ssh().Encrypt(Guid.NewGuid(), Unresolved));
    }

    [Fact]
    public void Encrypt_SshKey_DecryptsToTheSameLogin()
    {
        var ssh = Ssh();
        var workspace = Guid.NewGuid();

        var stored = ssh.Encrypt(workspace, new SshKeyServerAuth(ServerRequests.PrivateKey, ""));

        Assert.Equal((CredentialType.SshKey, ServerRequests.PrivateKeyFingerprint), (stored.Type, stored.KeyFingerprint));
        var credential = new Credential(workspace, null, stored.Type, stored.Ciphertext, stored.KeyAlgorithm, stored.KeyFingerprint, DateTime.UtcNow);
        Assert.Equal(new PrivateKeyAuth(ServerRequests.PrivateKey, null), ssh.Decrypt(credential));
    }
}
