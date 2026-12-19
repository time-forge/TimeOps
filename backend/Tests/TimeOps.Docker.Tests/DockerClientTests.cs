using System.Text;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Docker.Tests;

public sealed class DockerClientTests : IDisposable
{
    /// <summary>Quotes, $ and a trailing blank line: a value the remote shell must never parse.</summary>
    private const string Compose = "services:\n  web:\n    image: nginx:1.27\n    command: [\"sh\", \"-c\", \"echo '$HOME' `id` $(whoami)\"]\n\n";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private readonly LocalDockerHost _host = new();
    private readonly ComposeProject _project = new("shop");

    private DockerClient Client => new(_host, Timeout);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Check_ReportsVersions()
    {
        var versions = await Client.CheckAsync(Ct);

        Assert.Equal("27.5.1", versions.DockerVersion);
        Assert.Equal("2.30.0", versions.ComposeVersion);
        Assert.False(versions.UsesSudo);
    }

    /// <summary>
    /// A cancelled run stops the compose command it is in: TERM to the command reaches the script (the runner execs it,
    /// also when the login shell is dash), which passes it on to docker and exits; its script file is already gone.
    /// </summary>
    [Fact]
    public async Task Up_Cancelled_PassesTheSignalToCompose_AndLeavesNoScriptFile()
    {
        await Client.WriteAsync(_project, Compose, null, Ct);
        _host.Environment["FAKE_DOCKER_SLEEP_ON"] = "up";
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        void CancelWhenUp(string line, bool _)
        {
            if (line == "#sleeping") cts.Cancel();
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client.UpAsync(_project, 60, CancelWhenUp, cts.Token));

        Assert.True(_host.ExitedAfterTerm);
        Assert.Equal("cancelled\n", File.ReadAllText(_host.CancelledPath));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_host.Temp));
    }

    [Fact]
    public async Task Scripts_RemoveTheirOwnFile_WhenTheyEnd()
    {
        await Client.WriteAsync(_project, Compose, "TOKEN=\"x\"\n", Ct);
        await Client.CheckAsync(Ct);
        await Client.UpAsync(_project, 60, (_, _) => { }, Ct);

        Assert.Empty(Directory.EnumerateFileSystemEntries(_host.Temp));
    }

    [Fact]
    public async Task Check_WithoutDaemonAccess_FailsWithNoDaemonAccess()
    {
        _host.Environment["FAKE_DOCKER_DENY"] = "1";

        var error = await Assert.ThrowsAsync<DockerCommandException>(() => Client.CheckAsync(Ct));

        Assert.Equal(DockerFailure.NoDaemonAccess, error.Failure);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Write_StoresExactBytes_Mode600_AndNoValueOnTheCommandLine()
    {
        await Client.WriteAsync(_project, Compose, null, Ct);

        var file = Path.Combine(_host.ProjectDirectory("shop"), ComposeProject.ComposeFileName);
        Assert.Equal(Compose, await File.ReadAllTextAsync(file, Ct));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        Assert.All(_host.Commands, c => Assert.Equal(DockerScripts.Runner, c));
        // The script carries the file base64-encoded only.
        Assert.DoesNotContain("echo '$HOME'", _host.Scripts.Single());
        Assert.Contains(Convert.ToBase64String(Encoding.UTF8.GetBytes(Compose)), _host.Scripts.Single());
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Write_WithEnvFile_StoresItPrivate_AndWithoutRemovesIt()
    {
        const string env = "TIMEOPS_SECRET_DB=\"p$$ss\"\n";
        var file = Path.Combine(_host.ProjectDirectory("shop"), ".timeops.env");

        await Client.WriteAsync(_project, Compose, env, Ct);

        Assert.Equal(env, await File.ReadAllTextAsync(file, Ct));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        Assert.DoesNotContain("p$$ss", _host.Scripts.Last());

        await Client.UpAsync(_project, 60, (_, _) => { }, Ct);
        Assert.Contains(_host.DockerCalls, c => c.StartsWith($"compose --env-file {file} -p shop -f compose.yaml up", StringComparison.Ordinal));

        await Client.WriteAsync(_project, Compose, null, Ct);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task Validate_WithEnvFile_UsesATemporaryFile_NotTheProject()
    {
        await Client.ValidateAsync(_project, Compose, "TIMEOPS_SECRET_DB=\"x\"\n", (_, _) => { }, Ct);

        var call = Assert.Single(_host.DockerCalls, c => c.Contains("config --services", StringComparison.Ordinal));
        Assert.Matches("^compose --env-file /\\S+ -p shop ", call);
        Assert.False(Directory.Exists(_host.ProjectDirectory("shop")));
    }

    [Fact]
    public async Task Down_RemovesTheEnvFile()
    {
        await Client.WriteAsync(_project, Compose, "TIMEOPS_SECRET_DB=\"x\"\n", Ct);

        await Client.DownAsync(_project, Timeout, (_, _) => { }, Ct);

        Assert.False(File.Exists(Path.Combine(_host.ProjectDirectory("shop"), ".timeops.env")));
        Assert.True(File.Exists(Path.Combine(_host.ProjectDirectory("shop"), ComposeProject.ComposeFileName)));
    }

    [Fact]
    public async Task Validate_ReturnsServicesAndDistinctImages()
    {
        var plan = await Client.ValidateAsync(_project, Compose, null, (_, _) => { }, Ct);

        Assert.Equal(["web", "db"], plan.Services);
        Assert.Equal(["nginx:1.27", "postgres:17"], plan.Images);
        Assert.False(Directory.Exists(_host.ProjectDirectory("shop"))); // plan writes nothing
    }

    [Fact]
    public async Task DryRun_ReturnsChangesFromStderr_AndWritesNothing()
    {
        var lines = new List<string>();

        var plan = await Client.DryRunAsync(_project, Compose, null, (line, _) => lines.Add(line), Ct);

        Assert.Equal([new PlannedChange(PlannedKind.Container, "shop-web-1", "web", PlannedAction.Create)], plan);
        Assert.Equal(2, lines.Count);
        Assert.Contains(_host.DockerCalls, c => c.StartsWith("compose --dry-run -p shop --project-directory ", StringComparison.Ordinal)
                                                && c.EndsWith(" -f - up -d --remove-orphans", StringComparison.Ordinal));
        Assert.False(Directory.Exists(_host.ProjectDirectory("shop")));
    }

    [Fact]
    public async Task Up_RunsComposeUpInTheProjectDirectory_AndStreamsLines()
    {
        await Client.WriteAsync(_project, Compose, null, Ct);
        var lines = new List<string>();

        await Client.UpAsync(_project, 120, (line, _) => lines.Add(line), Ct);

        Assert.Contains(_host.DockerCalls, c => c == "compose -p shop -f compose.yaml up -d --remove-orphans --wait --wait-timeout 120");
        Assert.Contains(lines, l => l.StartsWith("ran: compose -p shop", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Pull_IgnoresPullFailures_ThenChecksEveryImageIsOnTheHost()
    {
        await Client.WriteAsync(_project, Compose, null, Ct);
        var lines = new List<string>();

        await Client.PullAsync(_project, Timeout, (line, _) => lines.Add(line), Ct);

        Assert.Contains(_host.DockerCalls, c => c.EndsWith("pull --ignore-buildable --ignore-pull-failures", StringComparison.Ordinal));
        Assert.Contains("image inspect --format {{len .RepoDigests}} nginx:1.27", _host.DockerCalls);
        Assert.Contains("image inspect --format {{len .RepoDigests}} postgres:17", _host.DockerCalls);
        Assert.DoesNotContain(lines, l => l.Contains("on this host only", StringComparison.Ordinal)); // both came from a registry
    }

    /// <summary>An image built on the host (no registry digest) cannot be pulled; the run goes on with it and says so.</summary>
    [Fact]
    public async Task Pull_ImageOnlyOnTheHost_IsUsed_AndLogged()
    {
        await Client.WriteAsync(_project, Compose, null, Ct);
        _host.Environment["FAKE_DOCKER_LOCAL_ONLY"] = "postgres:17";
        var lines = new List<string>();

        await Client.PullAsync(_project, Timeout, (line, _) => lines.Add(line), Ct);

        Assert.Contains("Image postgres:17 is on this host only (not on a registry): using it.", lines);
    }

    [Fact]
    public async Task Pull_ImageNeitherPulledNorOnTheHost_FailsWithItsName()
    {
        await Client.WriteAsync(_project, Compose, null, Ct);
        _host.Environment["FAKE_DOCKER_MISSING"] = "postgres:17";

        var error = await Assert.ThrowsAsync<DockerCommandException>(() => Client.PullAsync(_project, Timeout, (_, _) => { }, Ct));

        Assert.Equal(DockerFailure.CommandFailed, error.Failure);
        Assert.Contains("Image(s) neither pulled nor on the host: postgres:17", error.Message);
        Assert.DoesNotContain("nginx:1.27", error.Message);
    }

    [Fact]
    public async Task Pull_WhenComposeFails_ThrowsWithLastErrorLine()
    {
        await Client.WriteAsync(_project, Compose, null, Ct);
        _host.Environment["FAKE_DOCKER_FAIL"] = "pull";

        var error = await Assert.ThrowsAsync<DockerCommandException>(() => Client.PullAsync(_project, Timeout, (_, _) => { }, Ct));

        Assert.Equal(DockerFailure.CommandFailed, error.Failure);
        Assert.Contains("boom: pull failed", error.Message);
        Assert.Contains(DockerClient.Operations.Pull, error.Message);
    }

    [Fact]
    public async Task Up_WhenDockerHasNoAddressPoolLeft_ExplainsHowToFreeOrEnlargeThePools()
    {
        await Client.WriteAsync(_project, Compose, null, Ct);
        _host.Environment["FAKE_DOCKER_FAIL"] = "up";
        _host.Environment["FAKE_DOCKER_FAIL_MESSAGE"] =
            "failed to create network shop_default: Error response from daemon: all predefined address pools have been fully subnetted";

        var error = await Assert.ThrowsAsync<DockerCommandException>(() => Client.UpAsync(_project, 120, (_, _) => { }, Ct));

        Assert.Equal(DockerFailure.AddressPoolsExhausted, error.Failure);
        Assert.Contains("docker network prune", error.Message, StringComparison.Ordinal);
        Assert.Contains("default-address-pools", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Down_WithoutComposeFile_UsesTheProjectName()
    {
        await Client.DownAsync(_project, Timeout, (_, _) => { }, Ct);

        Assert.Contains(_host.DockerCalls, c => c == "compose -p shop down --remove-orphans");
    }

    [Fact]
    public async Task Ps_ReadsContainers()
    {
        var containers = await Client.PsAsync(_project, Ct);

        var web = Assert.Single(containers);
        Assert.Equal(("web", "shop-web-1", "nginx:1.27", "running", "", "Up 2 minutes"), (web.Service, web.Name, web.Image, web.State, web.Health, web.Status));
        Assert.Equal([new PortInfo("0.0.0.0", 8080, 80, "tcp"), new PortInfo("", null, 443, "tcp")], web.Ports);
    }

    [Fact]
    public async Task EnsureOwned_WithProjectFromAnotherFile_Throws()
    {
        _host.Environment["FAKE_DOCKER_LS"] = """[{"Name":"shop","Status":"running(1)","ConfigFiles":"/srv/shop/docker-compose.yml"}]""";

        var error = await Assert.ThrowsAsync<DockerCommandException>(() => Client.EnsureOwnedAsync(_project, Ct));

        Assert.Equal(DockerFailure.ForeignProject, error.Failure);
    }

    [Fact]
    public async Task EnsureOwned_WithOwnFileOrNoProject_Passes()
    {
        await Client.EnsureOwnedAsync(_project, Ct);
        var own = Path.Combine(_host.ProjectDirectory("shop"), ComposeProject.ComposeFileName);
        _host.Environment["FAKE_DOCKER_LS"] = $$"""[{"Name":"shop","Status":"running(1)","ConfigFiles":"{{own}}"},{"Name":"other","Status":"exited(1)","ConfigFiles":"/x.yml"}]""";

        await Client.EnsureOwnedAsync(_project, Ct);
    }

    [Fact]
    public void ParseContainers_ReadsArrayAndLines()
    {
        const string array = """[{"Service":"db","Name":"a-db-1","Image":"postgres:17","State":"exited","Status":"Exited (0)"}]""";
        const string lines = "{\"Service\":\"web\",\"Name\":\"a-web-1\",\"State\":\"running\",\"Health\":\"healthy\"}\n{\"Service\":\"db\",\"Name\":\"a-db-1\"}\n";

        Assert.Equal("exited", Assert.Single(DockerClient.ParseContainers(array)).State);
        Assert.Equal(["db", "web"], DockerClient.ParseContainers(lines).Select(c => c.Service));
        Assert.Empty(DockerClient.ParseContainers(" \n"));
        Assert.All(DockerClient.ParseContainers(lines), c => Assert.Empty(c.Ports));
    }

    [Fact]
    public void ParseContainers_ReadsPublishers_PublishedExposedAndUdp()
    {
        const string line = """{"Service":"dns","Name":"a-dns-1","Publishers":[{"URL":"127.0.0.1","TargetPort":53,"PublishedPort":5353,"Protocol":"udp"},{"URL":"::","TargetPort":53,"PublishedPort":5353,"Protocol":"tcp"},{"URL":"","TargetPort":9153,"PublishedPort":0,"Protocol":""},{"URL":"","TargetPort":0,"PublishedPort":0,"Protocol":"tcp"}]}""";

        var ports = Assert.Single(DockerClient.ParseContainers(line)).Ports;

        Assert.Equal([new PortInfo("127.0.0.1", 5353, 53, "udp"), new PortInfo("::", 5353, 53, "tcp"), new PortInfo("", null, 9153, "tcp")], ports);
    }

    [Fact]
    public void ParseContainers_ReadsNetworks_WithoutBuiltIns_Sorted()
    {
        const string line = """{"Service":"db","Name":"pg-db-1","Networks":"timeops-network,pg_default,bridge"}""";
        const string stopped = """{"Service":"db","Name":"pg-db-1","Networks":""}""";

        Assert.Equal(["pg_default", DockerNetworks.Shared], Assert.Single(DockerClient.ParseContainers(line)).Networks);
        Assert.Empty(Assert.Single(DockerClient.ParseContainers(stopped)).Networks);
    }

    [Fact]
    public async Task ContainerLogs_PassesTheOptions_AndMergesStderr()
    {
        var log = await Client.ContainerLogsAsync("shop-web-1", new ContainerLogOptions(50, 300, Timestamps: true), Ct);

        Assert.False(log.Truncated);
        Assert.Contains("line one", log.Text);
        Assert.Contains("line two", log.Text); // stderr of the container, same stream
        Assert.Contains("args: logs --tail 50 --since 300s --timestamps shop-web-1", log.Text);
    }

    [Fact]
    public async Task ContainerLogs_DefaultOptions_OnlyTail()
    {
        var log = await Client.ContainerLogsAsync("shop-web-1", new ContainerLogOptions(500, null, Timestamps: false), Ct);

        Assert.Contains("args: logs --tail 500 shop-web-1", log.Text);
    }

    [Fact]
    public async Task ContainerLogs_MissingContainer_Throws()
    {
        var error = await Assert.ThrowsAsync<DockerCommandException>(() =>
            Client.ContainerLogsAsync("missing", new ContainerLogOptions(10, null, false), Ct));

        Assert.Equal(DockerFailure.ContainerMissing, error.Failure);
        Assert.Contains("missing", error.Message);
    }

    [Theory]
    [InlineData("shop-web-1", true)]
    [InlineData("0123456789abcdef", true)]
    [InlineData("a.b_c-d", true)]
    [InlineData("-x", false)]
    [InlineData("x;rm", false)]
    [InlineData("x y", false)]
    [InlineData("a\n", false)]
    [InlineData("--privileged", false)]
    [InlineData("$(id)", false)]
    [InlineData("`id`", false)]
    [InlineData("", false)]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void ContainerRef_IsADockerName(string reference, bool valid) => Assert.Equal(valid, ContainerRef.IsValid(reference));

    [Fact]
    public void CutLog_KeepsTheEnd_AndDropsThePartialFirstLine()
    {
        var full = new string('a', 10) + "\n" + new string('b', DockerClient.MaxLogBytes);

        var cut = DockerClient.CutLog(full);

        Assert.True(cut.Truncated);
        Assert.Equal(new string('b', DockerClient.MaxLogBytes), cut.Text);
        Assert.False(DockerClient.CutLog("short\n").Truncated);
    }

    [Fact]
    public void CutLog_OneLineOverTheLimit_IsKept()
    {
        var line = new string('b', DockerClient.MaxLogBytes + 1);

        Assert.Equal(new ContainerLog(line, true), DockerClient.CutLog(line));
    }

    [Fact]
    public void ParseProjects_ReadsArrayAndLines_MissingFieldsAreEmpty()
    {
        const string lines = "warning: something\n{\"Name\":\"shop\",\"Status\":\"running(1)\",\"ConfigFiles\":\"/a.yml\"}\n{\"Name\":\"blog\"}\n";

        Assert.Equal([new ComposeProjectInfo("shop", "running(1)", "/a.yml"), new ComposeProjectInfo("blog", "", "")], DockerClient.ParseProjects(lines));
        Assert.Equal([new ComposeProjectInfo("", "", "")], DockerClient.ParseProjects("[{}]"));
        Assert.Empty(DockerClient.ParseProjects("null\n"));
        Assert.Empty(DockerClient.ParseProjects(" \n"));
    }

    [Fact]
    public async Task Up_LongErrorLine_IsCutInTheMessage()
    {
        await Client.WriteAsync(_project, Compose, null, Ct);
        _host.Environment["FAKE_DOCKER_FAIL"] = "up";
        _host.Environment["FAKE_DOCKER_FAIL_MESSAGE"] = new string('e', 20_000);

        var error = await Assert.ThrowsAsync<DockerCommandException>(() => Client.UpAsync(_project, 120, (_, _) => { }, Ct));

        Assert.Equal(DockerFailure.CommandFailed, error.Failure);
        Assert.InRange(error.Message.Length, 100, 10_000);
    }

    [Theory]
    [InlineData("pg_data", true)]
    [InlineData("0a.b-c", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("-v", false)]
    [InlineData("a/b", false)]
    [InlineData("../etc", false)]
    [InlineData("a\n", false)]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void VolumeRef_IsADockerName(string? name, bool valid) => Assert.Equal(valid, VolumeRef.IsValid(name));

    [Theory]
    [InlineData("nginx:1.27", true)]
    [InlineData("registry.example.com:5000/shop/web:v1", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("nginx", false)]
    [InlineData("Nginx:1", false)]
    [InlineData("nginx:1?force=1", false)]
    [InlineData("a/../b:1", false)]
    [InlineData("nginx:1\n", false)]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void ImageTagRef_IsANameWithATag(string? reference, bool valid) => Assert.Equal(valid, ImageTagRef.IsValid(reference));

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Refs_OverTheLengthLimit_AreRefused()
    {
        Assert.True(VolumeRef.IsValid(new string('v', VolumeRef.MaxLength)));
        Assert.False(VolumeRef.IsValid(new string('v', VolumeRef.MaxLength + 1)));
        Assert.False(ImageTagRef.IsValid(new string('i', ImageTagRef.MaxLength) + ":1"));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void ComposeProject_InvalidName_Throws() => Assert.Throws<ArgumentException>(() => new ComposeProject("shop;rm"));

    [Theory]
    [InlineData("shop", true)]
    [InlineData("my-app-2", true)]
    [InlineData("-shop", false)]
    [InlineData("Shop", false)]
    [InlineData("shop_1", false)]
    [InlineData("shop;rm", false)]
    [InlineData("shop\n", false)]
    [InlineData("--privileged", false)]
    [InlineData("$(id)", false)]
    [InlineData("`id`", false)]
    [InlineData("", false)]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void ProjectName_IsADnsLabel(string name, bool valid) => Assert.Equal(valid, ComposeProject.IsValidName(name));

    public void Dispose() => _host.Dispose();
}
