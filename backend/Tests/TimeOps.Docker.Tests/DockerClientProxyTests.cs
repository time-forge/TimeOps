using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Docker.Tests;

/// <summary>The proxy scripts (spec 2026-12-05-docker-domains-design) in a local <c>sh</c>: route files and the port check.</summary>
public sealed class DockerClientProxyTests : IDisposable
{
    private const string Route = "http:\n  routers:\n    shop: { rule: \"Host(`shop.example.com`)\" }\n";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private readonly LocalDockerHost _host = new();
    private readonly ComposeProject _proxy = new("timeops-proxy");

    private DockerClient Client => new(_host, Timeout);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Dynamic => Path.Combine(_host.ProjectDirectory("timeops-proxy"), DockerClient.ProxyFileDirectory);

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task ProxyFiles_WriteListRemove_ExactBytesPrivate()
    {
        await Client.WriteProxyFileAsync(_proxy, "app-shop.yaml", Route, Ct);
        await Client.WriteProxyFileAsync(_proxy, "timeops.yaml", "http: {}\n", Ct);

        var file = Path.Combine(Dynamic, "app-shop.yaml");
        Assert.Equal(Route, await File.ReadAllTextAsync(file, Ct));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        Assert.DoesNotContain("shop.example.com", string.Join('\n', _host.Scripts));
        Assert.Equal(["app-shop.yaml", "timeops.yaml"], (await Client.ListProxyFilesAsync(_proxy, Ct)).Order());

        await Client.RemoveProxyFileAsync(_proxy, "app-shop.yaml", Ct);
        await Client.RemoveProxyFileAsync(_proxy, "app-gone.yaml", Ct); // missing is fine

        Assert.Equal(["timeops.yaml"], await Client.ListProxyFilesAsync(_proxy, Ct));
        Assert.Empty(Directory.GetFiles(Dynamic, ".route.*"));
    }

    [Fact]
    public async Task ProxyFiles_DirectoryNotWritable_WithoutSudo_FailsWithTheFix()
    {
        Directory.CreateDirectory(Dynamic);
        File.SetUnixFileMode(Dynamic, UnixFileMode.UserRead | UnixFileMode.UserExecute); // like a root-owned directory
        try
        {
            var error = await Assert.ThrowsAsync<DockerCommandException>(() => Client.WriteProxyFileAsync(_proxy, "app-shop.yaml", Route, Ct));

            Assert.Equal(DockerFailure.ProxyDirectoryUnwritable, error.Failure);
            Assert.Contains("sudo chown", error.Message);
            Assert.Empty(Directory.GetFiles(Dynamic));
        }
        finally
        {
            File.SetUnixFileMode(Dynamic, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task ProxyFiles_RemoveMissingFile_NeedsNoWritableDirectory()
    {
        Directory.CreateDirectory(Dynamic);
        File.SetUnixFileMode(Dynamic, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            await Client.RemoveProxyFileAsync(_proxy, "app-gone.yaml", Ct);
        }
        finally
        {
            File.SetUnixFileMode(Dynamic, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task ProxyFiles_ListWithoutDirectory_IsEmpty()
    {
        Assert.Empty(await Client.ListProxyFilesAsync(_proxy, Ct));
    }

    [Theory]
    [InlineData("../compose.yaml")]
    [InlineData("a/b.yaml")]
    [InlineData("app-shop.yml")]
    [InlineData("App-Shop.yaml")]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task ProxyFiles_BadName_IsRefusedBeforeTheHost(string name)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Client.WriteProxyFileAsync(_proxy, name, Route, Ct));
        Assert.Empty(_host.Scripts);
    }

    [Fact]
    public async Task PortUsers_NamesThePublishingContainer()
    {
        _host.Environment["FAKE_DOCKER_PUBLISHED"] = "80";

        var users = await Client.PortUsersAsync([80, 1], Ct);

        var user = Assert.Single(users);
        Assert.Equal(80, user.Port);
        Assert.Contains("edge", user.Owner);
    }

    [Fact]
    public async Task PortUsers_OutOfRange_Throws()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Client.PortUsersAsync([0], Ct));
    }

    [Fact]
    public async Task ProxyAcmeError_ReturnsLastCertificateLineForTheHost()
    {
        _host.Environment["FAKE_DOCKER_LOGS"] = string.Join('\n',
            "level=error msg=\"Unable to obtain ACME certificate for domains [other.example.com]\" error=one",
            "level=error msg=\"Unable to obtain ACME certificate for domains [shop.example.com]\" error=first",
            "level=info msg=\"Router shop.example.com started\"",
            "level=error msg=\"Unable to obtain ACME certificate for domains [shop.example.com]\" error=\"acme: error: 403 :: urn:ietf:params:acme:error:unauthorized\"");

        var line = await Client.ProxyAcmeErrorAsync("timeops-proxy-traefik-1", "shop.example.com", TimeSpan.FromHours(1), Ct);

        Assert.NotNull(line);
        Assert.Contains("unauthorized", line);
        Assert.DoesNotContain("shop.example.com", string.Join('\n', _host.Scripts)); // a variable, never in the script text
        Assert.Contains(_host.DockerCalls, c => c.StartsWith("logs --since 3600s timeops-proxy-traefik-1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProxyAcmeError_NoMatch_ReturnsNull()
    {
        _host.Environment["FAKE_DOCKER_LOGS"] = "level=info msg=\"Configuration loaded\"";

        Assert.Null(await Client.ProxyAcmeErrorAsync("timeops-proxy-traefik-1", "shop.example.com", TimeSpan.FromMinutes(10), Ct));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task ProxyAcmeError_HostnameWithPatternCharacters_IsAFixedString()
    {
        _host.Environment["FAKE_DOCKER_LOGS"] = "level=error msg=\"Unable to obtain ACME certificate for domains [shopXexample.com]\"";

        Assert.Null(await Client.ProxyAcmeErrorAsync("timeops-proxy-traefik-1", "shop.example.com", TimeSpan.FromMinutes(10), Ct));
    }

    [Fact]
    public async Task BackupProxyAcme_MovesTheStoreAside()
    {
        var acme = Path.Combine(_host.ProjectDirectory("timeops-proxy"), "acme");
        Directory.CreateDirectory(acme);
        await File.WriteAllTextAsync(Path.Combine(acme, "acme.json"), "{}", Ct);

        await Client.BackupProxyAcmeAsync(_proxy, Ct);

        Assert.False(File.Exists(Path.Combine(acme, "acme.json")));
        var backup = Assert.Single(Directory.GetFiles(acme, "acme-*.json.bak"));
        Assert.Equal("{}", await File.ReadAllTextAsync(backup, Ct));
    }

    [Fact]
    public async Task BackupProxyAcme_NoStore_IsFine()
    {
        await Client.BackupProxyAcmeAsync(_proxy, Ct);
    }

    [Fact]
    public async Task BackupProxyAcme_NotMovable_WithoutSudo_FailsWithTheFix()
    {
        var acme = Path.Combine(_host.ProjectDirectory("timeops-proxy"), "acme");
        Directory.CreateDirectory(acme);
        await File.WriteAllTextAsync(Path.Combine(acme, "acme.json"), "{}", Ct);
        File.SetUnixFileMode(acme, UnixFileMode.UserRead | UnixFileMode.UserExecute); // like a root-owned directory
        try
        {
            var error = await Assert.ThrowsAsync<DockerCommandException>(() => Client.BackupProxyAcmeAsync(_proxy, Ct));

            Assert.Equal(DockerFailure.ProxyAcmeUnwritable, error.Failure);
            Assert.Contains("sudo mv", error.Message);
        }
        finally
        {
            File.SetUnixFileMode(acme, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    public void Dispose() => _host.Dispose();
}
