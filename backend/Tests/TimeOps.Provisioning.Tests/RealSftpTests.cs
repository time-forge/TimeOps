using System.Diagnostics;
using System.Text;
using TimeOps.Provisioning.Ssh;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Provisioning.Tests;

/// <summary>
/// The SFTP session against a real OpenSSH server in a container (<c>TIMEOPS_SFTP_E2E=1</c>, needs Docker). What matters here
/// cannot be faked: links, rights, modes and owners, as the server answers them.
/// </summary>
public sealed class RealSftpTests : IAsyncLifetime
{
    private const string EnableVariable = "TIMEOPS_SFTP_E2E";
    private const string Image = "alpine:3.21";
    private const string User = "deploy";
    private const string Password = "Sftp-Passw0rd!";
    private const string Home = "/home/deploy";
    private const int MaxEntries = 1000;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string? _container;
    private SshTarget _target = null!;
    private string _fingerprint = "";

    public async ValueTask InitializeAsync()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable(EnableVariable) == "1", $"Set {EnableVariable}=1 to run against a real SSH server in Docker.");
        var start = $"apk add --no-cache openssh >/dev/null && ssh-keygen -A >/dev/null && adduser -D {User} && echo '{User}:{Password}' | chpasswd && exec /usr/sbin/sshd -D -e";
        _container = (await DockerAsync("run", "-d", "--rm", "-p", "127.0.0.1::22", Image, "sh", "-c", start)).Trim();
        var port = int.Parse((await DockerAsync("port", _container, "22")).Trim().Split(':')[^1]);
        _target = new SshTarget("127.0.0.1", port, User, new PasswordAuth(Password));
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var shell = await new SshNetConnector().ConnectAsync(_target, null, Timeout, Ct);
                _fingerprint = shell.HostKey.Fingerprint;
                return;
            }
            catch (SshConnectException) when (attempt < 60)
            {
                await Task.Delay(500, Ct);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null) await DockerAsync("rm", "-f", _container);
    }

    private Task<ISftpSession> ConnectAsync() => new SshNetSftpConnector().ConnectAsync(_target, _fingerprint, Timeout, Timeout, Ct);

    /// <summary>Runs a script as root on the server and returns its output.</summary>
    private Task<string> RootAsync(string script) => DockerAsync("exec", _container!, "sh", "-c", script);

    private Task<string> UserAsync(string script) => DockerAsync("exec", "-u", User, "-w", Home, _container!, "sh", "-c", script);

    private static MemoryStream Text(string text) => new(Encoding.UTF8.GetBytes(text));

    private static async Task<SftpFailure> FailureAsync(Func<Task> action) => (await Assert.ThrowsAsync<SftpOperationException>(action)).Failure;

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Connect_AnotherHostKey_IsRefused()
    {
        var error = await Assert.ThrowsAsync<SshConnectException>(() =>
            new SshNetSftpConnector().ConnectAsync(_target, "SHA256:other", Timeout, Timeout, Ct));
        Assert.Equal(SshFailure.HostKeyMismatch, error.Failure);
        Assert.Equal(_fingerprint, error.PresentedHostKey!.Fingerprint);
    }

    [Fact]
    public async Task Connect_WithoutSubsystem_SaysSo()
    {
        await RootAsync("sed -i '/Subsystem/d' /etc/ssh/sshd_config; kill -HUP 1; sleep 1");
        Assert.Equal(SftpFailure.Unavailable, await FailureAsync(ConnectAsync));
    }

    [Fact]
    public async Task List_DescribesEntries_AndResolvesTheDirectory()
    {
        await UserAsync("mkdir -p d/sub; printf hello > d/file; chmod 640 d/file; ln -s /etc d/link; ln -s d alias");
        await using var sftp = await ConnectAsync();

        Assert.Equal(Home, sftp.HomeDirectory);
        var listing = await sftp.ListAsync($"{Home}/alias", MaxEntries, Ct);

        Assert.Equal($"{Home}/d", listing.Path);
        Assert.False(listing.Truncated);
        var byName = listing.Entries.ToDictionary(e => e.Name);
        Assert.Equal(["file", "link", "sub"], byName.Keys.Order());
        Assert.Equal((SftpEntryKind.File, 5L, "rw-r-----", $"{Home}/d/file"),
            (byName["file"].Kind, byName["file"].Size, byName["file"].Permissions, byName["file"].Path));
        Assert.Equal(SftpEntryKind.Symlink, byName["link"].Kind);
        Assert.Equal(SftpEntryKind.Directory, byName["sub"].Kind);
        Assert.True((DateTime.UtcNow - byName["file"].ModifiedAt).Duration() < TimeSpan.FromMinutes(5));
        Assert.True((await sftp.ListAsync($"{Home}/d", 2, Ct)).Truncated);
        Assert.Contains((await sftp.ListAsync("/", MaxEntries, Ct)).Entries, e => e.Path == "/etc");
    }

    [Fact]
    public async Task Failures_AreNamed()
    {
        await UserAsync("echo x > file; mkdir -p full/in");
        await using var sftp = await ConnectAsync();

        Assert.Equal(SftpFailure.NotFound, await FailureAsync(() => sftp.ListAsync($"{Home}/nope", MaxEntries, Ct)));
        Assert.Equal(SftpFailure.NotADirectory, await FailureAsync(() => sftp.ListAsync($"{Home}/file", MaxEntries, Ct)));
        Assert.Equal(SftpFailure.PermissionDenied, await FailureAsync(() => sftp.ListAsync("/root", MaxEntries, Ct)));
        Assert.Equal(SftpFailure.PermissionDenied, await FailureAsync(() => sftp.OpenReadAsync("/etc/shadow", Ct)));
        Assert.Equal(SftpFailure.PermissionDenied, await FailureAsync(() => sftp.UploadAsync("/etc", "new", Text("x"), false, Ct)));
        Assert.Equal(SftpFailure.NotAFile, await FailureAsync(() => sftp.OpenReadAsync($"{Home}/full", Ct)));
        Assert.Equal(SftpFailure.AlreadyExists, await FailureAsync(() => sftp.CreateDirectoryAsync($"{Home}/full", Ct)));
        Assert.Equal(SftpFailure.AlreadyExists, await FailureAsync(() => sftp.RenameAsync($"{Home}/file", "full", Ct)));
        Assert.Equal(SftpFailure.DirectoryNotEmpty, await FailureAsync(() => sftp.DeleteAsync($"{Home}/full", false, Ct)));
        Assert.True(sftp.IsConnected);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task RenameAndDelete_ActOnTheLink_NeverOnItsTarget()
    {
        await UserAsync("mkdir -p keep; echo x > keep/a; ln -s keep link; mkdir tree; ln -s ../keep tree/inner; echo y > tree/b");
        await using var sftp = await ConnectAsync();

        await sftp.RenameAsync($"{Home}/link", "renamed", Ct);
        Assert.Equal("keep", (await UserAsync("readlink renamed")).Trim());
        await sftp.DeleteAsync($"{Home}/renamed", recursive: true, Ct);
        await sftp.DeleteAsync($"{Home}/tree", recursive: true, Ct);

        Assert.Equal("keep keep/a", string.Join(' ', (await UserAsync("find keep | sort")).Split('\n', StringSplitOptions.RemoveEmptyEntries)));
        Assert.Equal("keep", (await UserAsync("ls")).Trim());
    }

    [Fact]
    public async Task Upload_New_ThenRead_IsTheSameContent()
    {
        var bytes = new byte[5_000_000];
        new Random(7).NextBytes(bytes);
        await using var sftp = await ConnectAsync();

        Assert.False(await sftp.UploadAsync(Home, "big file ü.bin", new MemoryStream(bytes), overwrite: false, Ct));

        var file = await sftp.OpenReadAsync($"{Home}/big file ü.bin", Ct);
        await using var content = file.Content;
        var copy = new MemoryStream();
        await content.CopyToAsync(copy, Ct);
        Assert.Equal(bytes.Length, file.Size);
        Assert.Equal(bytes, copy.ToArray());
        Assert.Equal("big file ü.bin", (await UserAsync("ls -A")).Split('\n')[^2]);
    }

    [Fact]
    public async Task Upload_Existing_NeedsOverwrite_AndKeepsTheMode()
    {
        await UserAsync("echo old > .env; chmod 600 .env; ln -s .env link");
        await using var sftp = await ConnectAsync();

        Assert.Equal(SftpFailure.AlreadyExists, await FailureAsync(() => sftp.UploadAsync(Home, ".env", Text("new"), false, Ct)));
        Assert.True(await sftp.UploadAsync(Home, "link", Text("new"), overwrite: true, Ct));

        Assert.Equal("new 600 .env", (await UserAsync("echo $(cat .env) $(stat -c %a .env) $(readlink link)")).Trim());
        Assert.Equal(".env link", string.Join(' ', (await UserAsync("ls -A | grep -v ash_history")).Split('\n', StringSplitOptions.RemoveEmptyEntries)));
    }

    [Fact]
    public async Task Upload_OverAFileOfAnotherOwner_KeepsTheOwner()
    {
        // Writable for the login user, but owned by root: it cannot be recreated with its owner, so the upload is copied into it.
        await RootAsync($"echo a-longer-old-text > {Home}/shared; chmod 666 {Home}/shared");
        await using var sftp = await ConnectAsync();

        Assert.True(await sftp.UploadAsync(Home, "shared", Text("new"), overwrite: true, Ct));

        Assert.Equal("new root 666", (await RootAsync($"cd {Home}; echo $(cat shared) $(stat -c '%U %a' shared)")).Trim());
        Assert.DoesNotContain("timeops-upload", await UserAsync("ls -A"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Upload_OverAFileOfAnotherOwner_SourceFails_LeavesTheOldFile()
    {
        await RootAsync($"echo old > {Home}/shared; chmod 666 {Home}/shared; echo old > {Home}/locked; chmod 644 {Home}/locked");
        await using var sftp = await ConnectAsync();

        await Assert.ThrowsAsync<IOException>(() => sftp.UploadAsync(Home, "shared", new BrokenStream(), overwrite: true, Ct));
        Assert.Equal(SftpFailure.PermissionDenied, await FailureAsync(() => sftp.UploadAsync(Home, "locked", Text("new"), true, Ct)));

        Assert.Equal("old old", (await RootAsync($"cd {Home}; echo $(cat shared locked)")).Trim());
        Assert.DoesNotContain("timeops-upload", await UserAsync("ls -A"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Upload_OverAFileInAFolderOfAnotherOwner_IsDenied_AndLeavesIt()
    {
        await RootAsync("mkdir /srv/app; echo old > /srv/app/file; chmod 666 /srv/app/file");
        await using var sftp = await ConnectAsync();

        Assert.Equal(SftpFailure.PermissionDenied, await FailureAsync(() => sftp.UploadAsync("/srv/app", "file", Text("new"), true, Ct)));

        Assert.Equal("old", (await RootAsync("cat /srv/app/file")).Trim());
    }

    [Fact]
    public async Task Upload_SourceFails_LeavesTheOldFileAndNothingElse()
    {
        await UserAsync("echo old > file");
        await using var sftp = await ConnectAsync();

        await Assert.ThrowsAsync<IOException>(() => sftp.UploadAsync(Home, "file", new BrokenStream(), overwrite: true, Ct));
        await Assert.ThrowsAsync<IOException>(() => sftp.UploadAsync(Home, "new", new BrokenStream(), overwrite: false, Ct));

        Assert.Equal("old", (await UserAsync("cat file")).Trim());
        Assert.Equal("file", (await UserAsync("ls -A | grep -v ash_history")).Trim());
    }

    /// <summary>The browser goes away after the first piece.</summary>
    private sealed class BrokenStream : MemoryStream
    {
        private bool _sent;

        public override bool CanSeek => false;

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_sent) throw new IOException("The client reset the request stream.");
            _sent = true;
            return Math.Min(count, 1000);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.Run(() => Read(buffer, offset, count), cancellationToken);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            new(Task.Run(() => Read(new byte[buffer.Length], 0, buffer.Length), cancellationToken));
    }

    private static async Task<string> DockerAsync(params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("docker", arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var error = process.StandardError.ReadToEndAsync();
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, $"docker {arguments[0]}: {await error}");
        return output;
    }
}
