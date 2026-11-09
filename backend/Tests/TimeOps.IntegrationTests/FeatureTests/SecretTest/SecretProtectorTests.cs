using Microsoft.Extensions.DependencyInjection;
using TimeOps.Application.Abstractions;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SecretTest;

public sealed class SecretProtectorTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private const string Plaintext = "-----BEGIN OPENSSH PRIVATE KEY----- super secret";
    private const string OtherPurpose = "other";
    private static readonly SecretScope Scope = new(Guid.CreateVersion7(), SecretPurposes.Credential);

    private ISecretProtector Protector()
    {
        _ = api.Server;
        return api.Services.CreateScope().ServiceProvider.GetRequiredService<ISecretProtector>();
    }

    [Fact]
    public void RoundTrip_ReturnsPlaintext_AndCiphertextIsVersioned()
    {
        var protector = Protector();

        var ciphertext = protector.Encrypt(Plaintext, Scope);

        Assert.StartsWith(DataProtectionScheme.Prefix, ciphertext, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", ciphertext, StringComparison.Ordinal);
        Assert.Equal(Plaintext, protector.Decrypt(ciphertext, Scope));
    }

    [Fact]
    public void Decrypt_WithOtherWorkspaceOrPurpose_Fails()
    {
        var protector = Protector();
        var ciphertext = protector.Encrypt(Plaintext, Scope);

        Assert.ThrowsAny<Exception>(() => protector.Decrypt(ciphertext, Scope with { WorkspaceId = Guid.CreateVersion7() }));
        Assert.ThrowsAny<Exception>(() => protector.Decrypt(ciphertext, Scope with { Purpose = OtherPurpose }));
    }

    [Fact]
    public void Json_RoundTrip()
    {
        var protector = Protector();

        var ciphertext = protector.EncryptJson(new Payload("a", 1), Scope);

        Assert.Equal(new Payload("a", 1), protector.DecryptJson<Payload>(ciphertext, Scope));
    }

    private sealed record Payload(string Name, int Count);
}

/// <summary>The scheme prefix the tests expect (kept here so the test does not depend on Infra internals).</summary>
internal static class DataProtectionScheme
{
    public const string Prefix = "dp1:";
}
