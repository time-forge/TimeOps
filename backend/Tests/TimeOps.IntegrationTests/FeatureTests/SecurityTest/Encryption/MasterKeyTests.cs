using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using TimeOps.Api.Configs;
using TimeOps.Application.Abstractions;
using TimeOps.Infra.Contexts;
using TimeOps.Infra.Extensions;
using TimeOps.Infra.Security;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.Encryption;

/// <summary>The master key that encrypts the key ring (docs/superpowers/specs/2026-11-23-master-key-design.md).</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class MasterKeyTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private static readonly byte[] AssociatedData = Encoding.UTF8.GetBytes("test");

    private static MasterKey NewKey() => MasterKey.FromBytes(RandomNumberGenerator.GetBytes(MasterKey.Length));

    // ---- cipher ----

    [Fact]
    public void Cipher_RoundTrip_ReturnsPlaintext()
    {
        var key = NewKey();
        var payload = MasterKeyCipher.Encrypt(key, "secret"u8, AssociatedData);

        Assert.Equal("secret"u8.ToArray(), MasterKeyCipher.Decrypt(key, payload, AssociatedData));
        Assert.Equal(MasterKeyCipher.Version, payload[0]);
    }

    [Fact]
    public void Cipher_OtherKey_NamesBothKeyIds()
    {
        var written = NewKey();
        var configured = NewKey();
        var payload = MasterKeyCipher.Encrypt(written, "secret"u8, AssociatedData);

        var error = Assert.Throws<CryptographicException>(() => MasterKeyCipher.Decrypt(configured, payload, AssociatedData));
        Assert.Contains(written.Id, error.Message);
        Assert.Contains(configured.Id, error.Message);
    }

    [Fact]
    public void Cipher_TamperedOrOtherUse_Fails()
    {
        var key = NewKey();
        var payload = MasterKeyCipher.Encrypt(key, "secret"u8, AssociatedData);
        var tampered = payload.ToArray();
        tampered[^1] ^= 0x01;

        Assert.Throws<CryptographicException>(() => MasterKeyCipher.Decrypt(key, tampered, AssociatedData));
        Assert.Throws<CryptographicException>(() => MasterKeyCipher.Decrypt(key, payload, "other use"u8));
        Assert.Throws<CryptographicException>(() => MasterKeyCipher.Decrypt(key, payload[..10], AssociatedData));
    }

    [Fact]
    public void Cipher_UnknownVersion_Fails()
    {
        var key = NewKey();
        var payload = MasterKeyCipher.Encrypt(key, "secret"u8, AssociatedData);
        payload[0] = MasterKeyCipher.Version + 1;

        Assert.Throws<CryptographicException>(() => MasterKeyCipher.Decrypt(key, payload, AssociatedData));
    }

    [Fact]
    public void MasterKey_WrongLength_IsRefused_WithoutShowingIt()
    {
        var shorter = RandomNumberGenerator.GetBytes(MasterKey.Length - 1);

        var error = Assert.Throws<ArgumentException>(() => MasterKey.FromBytes(shorter));

        Assert.DoesNotContain(Convert.ToBase64String(shorter), error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("c2hvcnQ=")]
    [InlineData("not base64!")]
    public void Source_MissingOrInvalidKey_Throws_WithoutShowingIt(string? configured)
    {
        var source = new ConfiguredMasterKeySource(Microsoft.Extensions.Options.Options.Create(new EncryptionOptions { MasterKey = configured }));

        var error = Assert.Throws<InvalidOperationException>(() => source.Get());

        Assert.Contains(EncryptionOptions.MasterKeySetting, error.Message, StringComparison.Ordinal);
        if (configured is not null) Assert.DoesNotContain(configured, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MasterKey_ToString_ShowsTheIdOnly()
    {
        var key = NewKey();

        Assert.Equal(key.Id, key.ToString());
        Assert.Equal(8, key.Id.Length);
    }

    // ---- settings ----

    [Fact]
    public void Options_Missing_ExplainsWhatToDo()
    {
        var problem = new EncryptionOptions().Problem();

        Assert.NotNull(problem);
        Assert.Contains($"{EncryptionOptions.MasterKeySetting} is required", problem);
        Assert.Contains("openssl rand -base64 32", problem);
        Assert.Contains("appsettings.Sample.json", problem);
    }

    [Theory]
    [InlineData("not base64!", "is not Base64")]
    [InlineData("c2hvcnQ=", "must be 32 bytes")]
    public void Options_InvalidValue_IsRefused(string value, string expected)
    {
        var problem = new EncryptionOptions { MasterKey = value }.Problem();

        Assert.NotNull(problem);
        Assert.Contains(expected, problem);
        Assert.DoesNotContain(value, problem); // never echo the value
    }

    [Fact]
    public void ScrubProcessEnvironment_RemovesEncryptionVariables_KeepsOthers()
    {
        // Child processes (helm, git) inherit the environment: the master key must not be there once it is loaded.
        const string key = "Encryption__MasterKey";
        const string other = "TIMEOPS_TEST_UNRELATED";
        Environment.SetEnvironmentVariable(key, "dummy-not-a-real-key");
        Environment.SetEnvironmentVariable(other, "stays");
        try
        {
            EncryptionConfig.ScrubProcessEnvironment();

            Assert.Null(Environment.GetEnvironmentVariable(key));
            Assert.Equal("stays", Environment.GetEnvironmentVariable(other));
        }
        finally
        {
            Environment.SetEnvironmentVariable(key, null);
            Environment.SetEnvironmentVariable(other, null);
        }
    }

    // ---- key ring in the database ----

    [Fact]
    public async Task CreateKey_WithMasterKey_StoresItEncrypted()
    {
        await api.CreateSignedInClientAsync(); // the sign-in cookie makes Data Protection create its first key

        await using var scope = api.Services.CreateAsyncScope();
        var rows = await scope.ServiceProvider.GetRequiredService<AppDbContext>().DataProtectionKeys.AsNoTracking().ToListAsync();

        Assert.NotEmpty(rows);
        Assert.All(rows, row => AssertProtected(row.Xml));
    }

    /// <summary>Data Protection's own wrapper around our element, and no secret left in plain XML.</summary>
    private static void AssertProtected(string? xml)
    {
        var key = XElement.Parse(xml!);
        var wrapper = Assert.Single(key.Descendants(KeyRingProtection.EncryptedSecretElement));
        Assert.StartsWith(typeof(MasterKeyXmlDecryptor).FullName!, (string?)wrapper.Attribute(KeyRingProtection.DecryptorTypeAttribute));
        Assert.Single(wrapper.Elements(MasterKeyXmlEncryptor.EncryptedElement));
        Assert.DoesNotContain(key.DescendantsAndSelf(), e => e.Attribute(KeyRingProtection.RequiresEncryptionAttribute) is not null);
    }

    [Fact]
    public async Task Protect_PlainKeyFromBefore_EncryptsItAndItsSecretsStillDecrypt()
    {
        // A key ring written without a master key (as every TimeOps before it), and a secret encrypted with it.
        var workspaceId = Guid.CreateVersion7();
        var scope = new SecretScope(workspaceId, "test");
        var keyDir = Directory.CreateTempSubdirectory("timeops-plain-keys-");
        string ciphertext;
        string plainXml;
        try
        {
            var before = new ServiceCollection().AddDataProtection()
                .SetApplicationName(InfraSetup.DataProtectionApplicationName)
                .PersistKeysToFileSystem(keyDir).Services.BuildServiceProvider();
            ciphertext = new DataProtectionSecretProtector(before.GetRequiredService<IDataProtectionProvider>()).Encrypt("s3cr3t", scope);
            plainXml = File.ReadAllText(keyDir.GetFiles("key-*.xml").Single().FullName);
            Assert.Contains(KeyRingProtection.RequiresEncryptionAttribute.LocalName, plainXml);
        }
        finally
        {
            keyDir.Delete(recursive: true);
        }

        await api.CreateSignedInClientAsync();
        await using (var write = api.Services.CreateAsyncScope())
        {
            var db = write.ServiceProvider.GetRequiredService<AppDbContext>();
            db.DataProtectionKeys.Add(new DataProtectionKey { FriendlyName = "key-plain-from-before", Xml = plainXml });
            await db.SaveChangesAsync();

            await write.ServiceProvider.GetRequiredService<KeyRingProtection>().ProtectAsync(CancellationToken.None);
        }

        await using var read = api.Services.CreateAsyncScope();
        var row = await read.ServiceProvider.GetRequiredService<AppDbContext>().DataProtectionKeys.AsNoTracking()
            .SingleAsync(k => k.FriendlyName == "key-plain-from-before");
        AssertProtected(row.Xml);

        // The running Api reads the protected key (unknown key id → Data Protection reloads the ring).
        Assert.Equal("s3cr3t", read.ServiceProvider.GetRequiredService<ISecretProtector>().Decrypt(ciphertext, scope));

        // Running it again changes nothing.
        await read.ServiceProvider.GetRequiredService<KeyRingProtection>().ProtectAsync(CancellationToken.None);
        var again = await read.ServiceProvider.GetRequiredService<AppDbContext>().DataProtectionKeys.AsNoTracking()
            .SingleAsync(k => k.FriendlyName == "key-plain-from-before");
        Assert.Equal(row.Xml, again.Xml);
    }

    [Fact]
    public async Task Protect_WithOtherMasterKey_FailsNamingBothKeyIds()
    {
        await api.CreateSignedInClientAsync();
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var other = NewKey();
        var protection = new KeyRingProtection(db, new FixedMasterKeySource(other), NullLogger<KeyRingProtection>.Instance);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => protection.ProtectAsync(CancellationToken.None));

        Assert.Contains(other.Id, error.Message);
        Assert.True(MasterKey.TryParse(TimeOpsApiFactory.TestMasterKey, out var configured, out _));
        Assert.Contains(configured!.Id, error.Message);
    }

    [Fact]
    public async Task Start_WithoutMasterKey_Fails()
    {
        await using var noKey = new NoMasterKeyApiFactory();

        var error = Assert.ThrowsAny<Exception>(() => noKey.CreateClient());

        Assert.Contains($"{EncryptionOptions.MasterKeySetting} is required", error.ToString());
    }

    private sealed class NoMasterKeyApiFactory : TimeOpsApiFactory
    {
        protected override bool DropsDatabaseOnDispose => false;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting(MasterKeySetting, "");
        }
    }

    private sealed class FixedMasterKeySource(MasterKey key) : IMasterKeySource
    {
        public MasterKey Get() => key;
    }
}
