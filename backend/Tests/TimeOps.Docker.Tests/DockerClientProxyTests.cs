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

    public void Dispose() => _host.Dispose();
}
