using Microsoft.Extensions.DependencyInjection;
using TimeOps.Application.Abstractions;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SecretTest;

[Trait(TestTraits.Category, TestTraits.Security)]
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

    [Theory]
    [InlineData("no scheme")]
    [InlineData(":empty")]
    [InlineData("dp9:later")]
    public void Decrypt_UnknownScheme_Throws(string ciphertext) =>
        Assert.Throws<InvalidOperationException>(() => Protector().Decrypt(ciphertext, Scope));

    [Theory]
    [MemberData(nameof(AppTest.SourceFormats.ManifestNames), MemberType = typeof(AppTest.SourceFormats))]
    public void RoundTrip_ApplicationSource_IsExact(string format)
    {
        var protector = Protector();
        var text = AppTest.SourceFormats.Manifests[format];
        var scope = new SecretScope(Guid.CreateVersion7(), SecretPurposes.AppYaml);

        var ciphertext = protector.Encrypt(text, scope);

        Assert.Equal(text, protector.Decrypt(ciphertext, scope), StringComparer.Ordinal);
        Assert.True(ciphertext.Length <= TimeOps.Domains.Entities.App.SourceCiphertextMaxLength);
    }

    [Fact]
    public void RoundTrip_Values_IsExact()
    {
        var protector = Protector();
        var scope = new SecretScope(Guid.CreateVersion7(), SecretPurposes.AppValues);

        Assert.Equal(AppTest.SourceFormats.Values, protector.Decrypt(protector.Encrypt(AppTest.SourceFormats.Values, scope), scope), StringComparer.Ordinal);
    }

    [Fact]
    public void LargestAllowedSource_FitsCiphertextColumn()
    {
        var protector = Protector();
        // 3-byte UTF-8 characters up to the byte limit: the worst case for the ciphertext column.
        var text = new string('ệ', TimeOps.Domains.Entities.App.YamlMaxBytes / 3);
        Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(text), TimeOps.Domains.Entities.App.YamlMaxBytes - 2, TimeOps.Domains.Entities.App.YamlMaxBytes);

        var ciphertext = protector.Encrypt(text, new SecretScope(Guid.CreateVersion7(), SecretPurposes.AppYaml));

        Assert.True(ciphertext.Length <= TimeOps.Domains.Entities.App.SourceCiphertextMaxLength, $"ciphertext {ciphertext.Length} chars");
    }

    [Fact]
    public void LargestAllowedKubeconfig_FitsCiphertextColumn()
    {
        var protector = Protector();
        var text = new string('ệ', TimeOps.Domains.Entities.Cluster.KubeconfigMaxBytes / 3);

        var ciphertext = protector.Encrypt(text, new SecretScope(Guid.CreateVersion7(), SecretPurposes.Kubeconfig));

        Assert.True(ciphertext.Length <= TimeOps.Domains.Entities.Cluster.KubeconfigCiphertextMaxLength, $"ciphertext {ciphertext.Length} chars");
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
