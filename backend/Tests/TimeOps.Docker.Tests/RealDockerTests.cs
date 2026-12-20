using System.Diagnostics;
using Xunit;

namespace TimeOps.Docker.Tests;

/// <summary>
/// The engine's scripts against the real Docker of this machine (a local <c>sh</c>, no SSH), to catch compose flags or
/// output formats a Docker version does not have. Opt-in: <c>TIMEOPS_DOCKER_E2E=1</c>; pulls <c>nginx:alpine</c> and
/// starts a project named <see cref="ProjectName"/>, removed at the end.
/// </summary>
public sealed class RealDockerTests : IDisposable
{
    public const string EnableVariable = "TIMEOPS_DOCKER_E2E";
    private const string ProjectName = "timeops-e2e-web";
    private const string Compose = """
        services:
          web:
            image: nginx:alpine
            environment:
              SECRET: ${TIMEOPS_SECRET_TRICKY}
            healthcheck:
              test: ["CMD", "wget", "-q", "-O", "/dev/null", "http://127.0.0.1/"]
              interval: 2s
              retries: 15
        """;

    /// <summary>Quotes, $, backticks, an interpolation, a comment sign, a tab and a newline: must reach the container as is.</summary>
    private const string Tricky = "p'q\"r$HOME `id` ${OTHER} $$ #c\tt\nline2\\end";

    private static readonly string Env = ComposeEnvFile.Format(new Dictionary<string, string> { [ComposeEnvFile.Variable("TRICKY")] = Tricky });

    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(3);
    private readonly string _home = Path.Combine(Path.GetTempPath(), "timeops-docker-e2e-" + Guid.NewGuid().ToString("N"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ComposeLifecycle_OnRealDocker_Works()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable(EnableVariable) == "1", $"Set {EnableVariable}=1 to run against the local Docker.");
        Directory.CreateDirectory(_home);
        var client = new DockerClient(new LocalShell(_home), Timeout);
        var project = new ComposeProject(ProjectName);
        var lines = new List<string>();
        void Log(string line, bool _) => lines.Add(line);

        var versions = await client.CheckAsync(Ct);
        Assert.NotEmpty(versions.DockerVersion);

        var plan = await client.ValidateAsync(project, Compose, Env, Log, Ct);
        Assert.Equal(["web"], plan.Services);
        Assert.Equal(["nginx:alpine"], plan.Images);

        await client.EnsureOwnedAsync(project, Ct);
        var fresh = await client.DryRunAsync(project, Compose, Env, Log, Ct);
        Assert.Contains(fresh, c => c is { Kind: PlannedKind.Container, Service: "web", Action: PlannedAction.Create });
        await client.WriteAsync(project, Compose, Env, Ct);
        try
        {
            await client.PullAsync(project, Timeout, Log, Ct);
            await client.UpAsync(project, 120, Log, Ct);
            await client.EnsureOwnedAsync(project, Ct); // now running from our own file
            var again = await client.DryRunAsync(project, Compose, Env, Log, Ct);
            Assert.Contains(again, c => c is { Kind: PlannedKind.Container, Service: "web", Action: PlannedAction.Unchanged });
            var changed = await client.DryRunAsync(project, Compose.Replace("retries: 15", "retries: 16"), Env, Log, Ct);
            Assert.Contains(changed, c => c is { Kind: PlannedKind.Container, Service: "web", Action: PlannedAction.Recreate });

            var running = Assert.Single(await client.PsAsync(project, Ct));
            Assert.Contains("SECRET=" + Tricky, await ContainerEnvAsync(running.Name));
            Assert.Equal("running", running.State);
            Assert.Equal("healthy", running.Health);

            // nginx logs every health check request: the last lines, with timestamps, of a container by its name.
            var log = await client.ContainerLogsAsync(running.Name, new ContainerLogOptions(5, 600, Timestamps: true), Ct);
            Assert.False(log.Truncated);
            Assert.InRange(log.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length, 1, 5);
            var missing = await Assert.ThrowsAsync<DockerCommandException>(() =>
                client.ContainerLogsAsync("timeops-e2e-no-such-container", new ContainerLogOptions(5, null, false), Ct));
            Assert.Equal(DockerFailure.ContainerMissing, missing.Failure);
        }
        finally
        {
            await client.DownAsync(project, Timeout, Log, Ct);
        }
        Assert.Empty(await client.PsAsync(project, Ct));
    }

    /// <summary>
    /// An image built on this machine (on no registry, like a TimeOps build): Pull cannot pull it, says it is used as it
    /// is, and Up starts it. An image that is nowhere fails Pull with its name.
    /// </summary>
    [Fact]
    public async Task Pull_ImageOnlyOnTheHost_IsUsed_OnRealDocker()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable(EnableVariable) == "1", $"Set {EnableVariable}=1 to run against the local Docker.");
        Directory.CreateDirectory(_home);
        var image = "timeops-e2e-local:" + Guid.NewGuid().ToString("N")[..12];
        var context = Path.Combine(_home, "context");
        Directory.CreateDirectory(context);
        await File.WriteAllTextAsync(Path.Combine(context, "Dockerfile"), "FROM nginx:alpine\nLABEL io.timeops.e2e=local\n", Ct);
        Assert.Equal(0, await DockerExitAsync("build", "-q", "-t", image, context));
        var client = new DockerClient(new LocalShell(_home), Timeout);
        var project = new ComposeProject(ProjectName + "-local");
        var lines = new List<string>();
        void Log(string line, bool _) => lines.Add(line);
        try
        {
            await client.WriteAsync(project, $"services:\n  web:\n    image: {image}\n", null, Ct);
            await client.PullAsync(project, Timeout, Log, Ct);
            Assert.Contains($"Image {image} is on this host only (not on a registry): using it.", lines);
            await client.UpAsync(project, 60, Log, Ct);
            Assert.Equal("running", Assert.Single(await client.PsAsync(project, Ct)).State);

            await client.WriteAsync(project, "services:\n  web:\n    image: timeops-e2e-nowhere-" + Guid.NewGuid().ToString("N")[..12] + ":1\n", null, Ct);
            var missing = await Assert.ThrowsAsync<DockerCommandException>(() => client.PullAsync(project, Timeout, Log, Ct));
            Assert.Contains("neither pulled nor on the host: timeops-e2e-nowhere-", missing.Message);
        }
        finally
        {
            await client.WriteAsync(project, $"services:\n  web:\n    image: {image}\n", null, Ct);
            await client.DownAsync(project, Timeout, Log, Ct);
            await DockerExitAsync("image", "rm", "-f", image);
        }
    }

    /// <summary>
    /// A shell in a running container through the Docker API over <c>dial-stdio</c>: TTY, size, quotes, Ctrl+C, exit code,
    /// and the cleanup of processes left when the client leaves.
    /// </summary>
    [Fact]
    public async Task ContainerShell_OnRealDocker_Works()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable(EnableVariable) == "1", $"Set {EnableVariable}=1 to run against the local Docker.");
        Directory.CreateDirectory(_home);
        var client = new DockerClient(new LocalShell(_home), Timeout);
        var project = new ComposeProject(ProjectName + "-exec");
        void Log(string line, bool _) { }
        await client.WriteAsync(project, Compose, Env, Ct);
        try
        {
            await client.UpAsync(project, 120, Log, Ct);
            var container = Assert.Single(await client.PsAsync(project, Ct)).Name;

            var missing = await Assert.ThrowsAsync<DockerCommandException>(() => client.OpenContainerShellAsync("timeops-e2e-no-such", 80, 24, Ct));
            Assert.Equal(DockerFailure.ContainerMissing, missing.Failure);

            // A session that exits by itself: output, TTY size, quotes intact, exit code.
            await using (var shell = await client.OpenContainerShellAsync(container, 120, 40, Ct))
            {
                await shell.WriteAsync("tty; stty size; printf 'p\\x27q\"r$HOME\\n'; exit 3\n"u8.ToArray(), Ct);
                var output = await ReadAllAsync(shell);
                Assert.Contains("/dev/pts/", output);
                Assert.Contains("40 120", output);
                Assert.Contains("p'q\"r$HOME", output);
                Assert.Equal(3, await shell.ExitCodeAsync(Ct));
            }

            // A session left while a command runs: the cleanup stops its processes.
            var left = await client.OpenContainerShellAsync(container, 80, 24, Ct);
            await left.WriteAsync("sleep 300\n"u8.ToArray(), Ct);
            await Task.Delay(500, Ct);
            await left.DisposeAsync();
            await Task.Delay(1500, Ct);
            Assert.DoesNotContain("sleep 300", await ContainerProcessesAsync(container));
        }
        finally
        {
            await client.DownAsync(project, Timeout, Log, Ct);
        }
    }

    /// <summary>
    /// Two projects whose service is named <c>db</c> join the shared network under their project names: a third container
    /// on the network reaches both by those names, and <c>db</c> does not resolve there. Leaves the network (never removed).
    /// </summary>
    [Fact]
    public async Task SharedNetwork_OnRealDocker_AliasesOnly()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable(EnableVariable) == "1", $"Set {EnableVariable}=1 to run against the local Docker.");
        Directory.CreateDirectory(_home);
        var client = new DockerClient(new LocalShell(_home), Timeout);
        const string compose = "services:\n  db:\n    image: nginx:alpine\n";
        ComposeProject[] projects = [new(ProjectName + "-a"), new(ProjectName + "-b")];
        void Log(string line, bool _) { }
        try
        {
            await using (var api = await client.OpenApiSessionAsync(Ct))
                await api.EnsureNetworkAsync(DockerNetworks.Shared, Ct);
            await using (var api = await client.OpenApiSessionAsync(Ct))
                Assert.False((await api.EnsureNetworkAsync(DockerNetworks.Shared, Ct)).Created);
            foreach (var project in projects)
            {
                await client.WriteAsync(project, compose, null, Ct);
                await client.UpAsync(project, 120, Log, Ct);
                var container = Assert.Single(await client.PsAsync(project, Ct)).Name;
                await using var api = await client.OpenApiSessionAsync(Ct);
                await api.ConnectNetworkAsync(DockerNetworks.Shared, container, Ct, [project.Name]);
                await api.ConnectNetworkAsync(DockerNetworks.Shared, container, Ct, [project.Name]); // again: no error
                Assert.Contains(DockerNetworks.Shared, Assert.Single(await client.PsAsync(project, Ct)).Networks);
            }

            var probe = $"wget -q -T 5 -O /dev/null http://{projects[0].Name}/ && wget -q -T 5 -O /dev/null http://{projects[1].Name}/ "
                + "&& ! nslookup db >/dev/null 2>&1";
            Assert.Equal(0, await DockerExitAsync("run", "--rm", "--network", DockerNetworks.Shared, "nginx:alpine", "sh", "-c", probe));
        }
        finally
        {
            foreach (var project in projects) await client.DownAsync(project, Timeout, Log, Ct);
        }
    }

    /// <summary>
    /// A project with a named volume and a bind mount: the volume is listed by the compose label with its key, the running
    /// container's mounts show both, sizes come back, removing the mounted volume answers "in use", and after <c>down</c> it
    /// is removed (then "not found").
    /// </summary>
    [Fact]
    public async Task Volumes_OnRealDocker_ListMountsSizesAndRemove()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable(EnableVariable) == "1", $"Set {EnableVariable}=1 to run against the local Docker.");
        Directory.CreateDirectory(_home);
        var client = new DockerClient(new LocalShell(_home), Timeout);
        const string compose = "services:\n  web:\n    image: nginx:alpine\n    volumes:\n      - data:/data\n      - ./html:/usr/share/nginx/html:ro\nvolumes:\n  data:\n";
        var project = new ComposeProject(ProjectName + "-vol");
        var volume = project.Name + "_data";
        void Log(string line, bool _) { }
        try
        {
            await client.WriteAsync(project, compose, null, Ct);
            await client.UpAsync(project, 120, Log, Ct);
            await using var api = await client.OpenApiSessionAsync(Ct);

            var listed = Assert.Single(await api.ListVolumesAsync(project.Name, Ct));
            Assert.Equal((volume, "data", project.Name, "local"), (listed.Name, listed.ComposeVolume, listed.Project, listed.Driver));
            Assert.NotNull(listed.CreatedAt);
            var container = Assert.Single(await api.ListProjectMountsAsync(project.Name, Ct));
            Assert.Equal("web", container.Service);
            Assert.Contains(container.Mounts, m => m is { Type: ContainerMount.VolumeType, Destination: "/data", ReadOnly: false } && m.Name == volume);
            Assert.Contains(container.Mounts, m => m is { Type: ContainerMount.BindType, Destination: "/usr/share/nginx/html", ReadOnly: true }
                && m.Source!.EndsWith("/html", StringComparison.Ordinal));
            Assert.True((await api.VolumeSizesAsync(Ct)).ContainsKey(volume));
            Assert.Equal(VolumeRemoval.InUse, await api.RemoveVolumeAsync(volume, Ct));
            Assert.Equal([container.Container], await api.ListVolumeUsersAsync(volume, Ct));

            await client.DownAsync(project, Timeout, Log, Ct);
            Assert.Empty(await api.ListProjectMountsAsync(project.Name, Ct));
            Assert.Equal(VolumeRemoval.Removed, await api.RemoveVolumeAsync(volume, Ct));
            Assert.Equal(VolumeRemoval.NotFound, await api.RemoveVolumeAsync(volume, Ct));
            Assert.Null(await api.InspectVolumeAsync(volume, Ct));
        }
        finally
        {
            await client.DownAsync(project, Timeout, Log, Ct);
            await DockerExitAsync("volume", "rm", "-f", volume);
        }
    }

    /// <summary>
    /// A project's container on the host list with its compose labels; stop (twice: already stopped), start, restart; its
    /// running image listed by id and refused while in use; remove (twice: not found). No prune and no image removal: they
    /// would touch the machine's own images.
    /// </summary>
    [Fact]
    public async Task HostContainersAndImages_OnRealDocker_ListActAndRemove()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable(EnableVariable) == "1", $"Set {EnableVariable}=1 to run against the local Docker.");
        Directory.CreateDirectory(_home);
        var client = new DockerClient(new LocalShell(_home), Timeout);
        var project = new ComposeProject(ProjectName + "-host");
        void Log(string line, bool _) { }
        try
        {
            await client.WriteAsync(project, "services:\n  web:\n    image: nginx:alpine\n", null, Ct);
            await client.UpAsync(project, 120, Log, Ct);
            await using var api = await client.OpenApiSessionAsync(Ct);

            var container = Assert.Single(await api.ListContainersAsync(Ct), c => c.Project == project.Name);
            Assert.Equal(("web", "running"), (container.Service, container.State));
            Assert.Contains(container.Ports, p => p.ContainerPort == 80);
            Assert.NotNull(container.CreatedAt);

            Assert.Equal(ContainerActionResult.Done, await api.ContainerActionAsync(container.Name, ContainerAction.Stop, Ct));
            Assert.Equal(ContainerActionResult.AlreadyDone, await api.ContainerActionAsync(container.Name, ContainerAction.Stop, Ct));
            Assert.Equal("exited", (await api.ListContainersAsync(Ct)).Single(c => c.Name == container.Name).State);
            Assert.Equal(ContainerActionResult.Done, await api.ContainerActionAsync(container.Name, ContainerAction.Start, Ct));
            Assert.Equal(ContainerActionResult.Done, await api.ContainerActionAsync(container.Name, ContainerAction.Restart, Ct));
            Assert.Equal("running", (await api.ListContainersAsync(Ct)).Single(c => c.Name == container.Name).State);

            var image = Assert.Single(await api.ListImagesAsync(Ct), i => i.Id == container.ImageId);
            Assert.Contains("nginx:alpine", image.Tags);
            Assert.True(image.SizeBytes > 0);
            Assert.True(ImageRef.IsValid(image.Id));
            Assert.Equal(ImageRemoval.InUse, await api.RemoveImageAsync(image.Id, Ct)); // a running container's image

            // Details and an extra tag: added, seen, removed (the image keeps nginx:alpine).
            var extraTag = "timeops-e2e/nginx:" + Guid.NewGuid().ToString("N")[..12];
            var detail = await api.InspectImageAsync(image.Id, Ct);
            Assert.NotNull(detail);
            Assert.False(string.IsNullOrEmpty(detail.Architecture));
            Assert.True(detail.Layers > 0);
            Assert.Contains("80/tcp", detail.ExposedPorts);
            Assert.True(await api.TagImageAsync(image.Id, extraTag, Ct));
            Assert.Contains(extraTag, (await api.InspectImageAsync(image.Id, Ct))!.Tags);
            Assert.Equal(ImageRemoval.Removed, await api.UntagImageAsync(extraTag, Ct));
            Assert.DoesNotContain(extraTag, (await api.InspectImageAsync(image.Id, Ct))!.Tags);
            Assert.Equal(ImageRemoval.NotFound, await api.UntagImageAsync(extraTag, Ct));

            Assert.Equal(ContainerRemoval.Removed, await api.RemoveContainerAsync(container.Name, Ct));
            Assert.Equal(ContainerRemoval.NotFound, await api.RemoveContainerAsync(container.Name, Ct));
            Assert.Equal(ContainerActionResult.NotFound, await api.ContainerActionAsync(container.Name, ContainerAction.Start, Ct));
        }
        finally
        {
            await client.DownAsync(project, Timeout, Log, Ct);
        }
    }

    /// <summary>
    /// A workspace variable in <c>environment:</c> and in the <c>content:</c> of a compose config reaches the container byte for
    /// byte; changing only its value in the env file recreates the container that has it in its environment (nothing in the
    /// compose file changes). Compose 2.32 does not for a config's content, so a run also changes a label of that service
    /// (<c>DockerConfigRollout</c> in Application); without this label change the container must be seen to stay, or the label is not needed any more.
    /// </summary>
    [Fact]
    public async Task Variables_OnRealDocker_ExactBytes_AndChangeRecreates()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable(EnableVariable) == "1", $"Set {EnableVariable}=1 to run against the local Docker.");
        Directory.CreateDirectory(_home);
        var client = new DockerClient(new LocalShell(_home), Timeout);
        var project = new ComposeProject(ProjectName + "-vars");
        void Log(string line, bool _) { }
        const string compose = """
            services:
              env:
                image: nginx:alpine
                environment:
                  API_URL: ${TIMEOPS_VAR_API_URL}
              file:
                image: nginx:alpine
                labels: { io.timeops.values-checksum: "1" }
                configs:
                  - source: app
                    target: /etc/app.conf
            configs:
              app:
                content: "${TIMEOPS_VAR_API_URL}"
            """;
        static string EnvOf(string value) => ComposeEnvFile.Format(new Dictionary<string, string> { [ComposeEnvFile.WorkspaceVariable("API_URL")] = value });
        async Task<Dictionary<string, string>> IdsAsync() =>
            (await client.PsAsync(project, Ct)).ToDictionary(c => c.Service, c => DockerOutputAsync("inspect", "--format", "{{.Id}}", c.Name).Result.Trim());
        try
        {
            await client.WriteAsync(project, compose, EnvOf(Tricky), Ct);
            await client.UpAsync(project, 120, Log, Ct);
            var before = await IdsAsync();
            var running = (await client.PsAsync(project, Ct)).ToDictionary(c => c.Service, c => c.Name);
            Assert.Contains("API_URL=" + Tricky, await ContainerEnvAsync(running["env"]));
            Assert.Equal(Tricky, await DockerOutputAsync("exec", running["file"], "cat", "/etc/app.conf"));

            await client.WriteAsync(project, compose, EnvOf(Tricky), Ct);
            await client.UpAsync(project, 120, Log, Ct);
            Assert.Equal(before, await IdsAsync()); // same value: nothing is recreated

            await client.WriteAsync(project, compose, EnvOf("https://new.example.com"), Ct);
            await client.UpAsync(project, 120, Log, Ct);
            var after = await IdsAsync();
            Assert.NotEqual(before["env"], after["env"]);
            running = (await client.PsAsync(project, Ct)).ToDictionary(c => c.Service, c => c.Name);
            Assert.Contains("API_URL=https://new.example.com", await ContainerEnvAsync(running["env"]));
            Assert.Equal(before["file"], after["file"]);

            await client.WriteAsync(project, compose.Replace("\"1\"", "\"2\""), EnvOf("https://new.example.com"), Ct);
            await client.UpAsync(project, 120, Log, Ct);
            Assert.NotEqual(before["file"], (await IdsAsync())["file"]);
            Assert.Equal(after["env"], (await IdsAsync())["env"]); // the other service is left alone
            running = (await client.PsAsync(project, Ct)).ToDictionary(c => c.Service, c => c.Name);
            Assert.Equal("https://new.example.com", await DockerOutputAsync("exec", running["file"], "cat", "/etc/app.conf"));
        }
        finally
        {
            await client.DownAsync(project, Timeout, Log, Ct);
        }
    }

    private static async Task<string> DockerOutputAsync(params string[] args)
    {
        using var process = Process.Start(new ProcessStartInfo("docker", args) { RedirectStandardOutput = true })!;
        var text = await process.StandardOutput.ReadToEndAsync(Ct);
        await process.WaitForExitAsync(Ct);
        return text;
    }

    private static async Task<int> DockerExitAsync(params string[] args)
    {
        using var process = Process.Start(new ProcessStartInfo("docker", args) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        await process.StandardOutput.ReadToEndAsync(Ct);
        await process.StandardError.ReadToEndAsync(Ct);
        await process.WaitForExitAsync(Ct);
        return process.ExitCode;
    }

    private static async Task<string> ReadAllAsync(ContainerShell shell)
    {
        var text = new System.Text.StringBuilder();
        var buffer = new byte[4096];
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        int n;
        while ((n = await shell.ReadAsync(buffer, limit.Token)) > 0) text.Append(System.Text.Encoding.UTF8.GetString(buffer, 0, n));
        return text.ToString();
    }

    private static async Task<string> ContainerProcessesAsync(string container)
    {
        using var process = Process.Start(new ProcessStartInfo("docker", ["top", container]) { RedirectStandardOutput = true })!;
        var text = await process.StandardOutput.ReadToEndAsync(Ct);
        await process.WaitForExitAsync(Ct);
        return text;
    }

    /// <summary>The container's environment as Docker stores it (one entry per variable).</summary>
    private static async Task<IReadOnlyList<string>> ContainerEnvAsync(string container)
    {
        var start = new ProcessStartInfo("docker", ["inspect", "--format", "{{json .Config.Env}}", container]) { RedirectStandardOutput = true };
        using var process = Process.Start(start)!;
        var json = await process.StandardOutput.ReadToEndAsync(Ct);
        await process.WaitForExitAsync(Ct);
        return System.Text.Json.JsonSerializer.Deserialize<List<string>>(json) ?? [];
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_home)) Directory.Delete(_home, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>Runs the command in a local <c>sh</c> with the machine's PATH and a temp HOME.</summary>
    private sealed class LocalShell(string home) : IDockerShell
    {
        public async Task<int> RunAsync(string command, string stdin, TimeSpan timeout, Action<string, bool> onLine, CancellationToken ct)
        {
            var start = new ProcessStartInfo("/bin/sh", ["-c", command])
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            start.Environment["HOME"] = home;
            // Docker Desktop keeps the compose plugin under the real ~/.docker.
            if (!start.Environment.ContainsKey("DOCKER_CONFIG"))
                start.Environment["DOCKER_CONFIG"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".docker");
            using var process = Process.Start(start)!;
            process.OutputDataReceived += (_, e) => { if (e.Data is not null) onLine(e.Data, false); };
            process.ErrorDataReceived += (_, e) => { if (e.Data is not null) onLine(e.Data, true); };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            await process.StandardInput.WriteAsync(stdin);
            process.StandardInput.Close();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(timeout);
            await process.WaitForExitAsync(limit.Token);
            process.WaitForExit();
            return process.ExitCode;
        }

        /// <summary>The command (<c>dial-stdio</c>) as a local process: its stdin / stdout as the byte stream, like an SSH channel.</summary>
        public Task<IDockerStream> OpenStreamAsync(string command, CancellationToken ct)
        {
            var start = new ProcessStartInfo("/bin/sh", ["-c", command])
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            start.Environment["HOME"] = home;
            if (!start.Environment.ContainsKey("DOCKER_CONFIG"))
                start.Environment["DOCKER_CONFIG"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".docker");
            var process = Process.Start(start)!;
            process.ErrorDataReceived += (_, _) => { };
            process.BeginErrorReadLine();
            return Task.FromResult<IDockerStream>(new ProcessStream(process));
        }
    }

    private sealed class ProcessStream(Process process) : IDockerStream
    {
        public int? ExitStatus => process.HasExited ? process.ExitCode : null;

        public async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
        {
            await process.StandardInput.BaseStream.WriteAsync(data, ct);
            await process.StandardInput.BaseStream.FlushAsync(ct);
        }

        public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct) => process.StandardOutput.BaseStream.ReadAsync(buffer, ct);

        public ValueTask DisposeAsync()
        {
            try
            {
                process.StandardInput.Close();
                if (!process.WaitForExit(2000)) process.Kill();
            }
            catch (InvalidOperationException)
            {
            }
            process.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
