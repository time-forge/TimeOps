using System.Text;
using TimeOps.Security.Tests;
using TimeOps.Sources.Git;
using TimeOps.Sources.Tests.Support;
using Xunit;

namespace TimeOps.Sources.Tests;

public sealed class GitRunnerTests : IDisposable
{
    private const string Token = "ghp_s3cr3tT0kenValue";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _dir = Directory.CreateTempSubdirectory("timeops-git-runner").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private SourcesOptions Options(string? gitPath = null, int timeout = 30) => new()
    {
        CacheDirectory = Path.Combine(_dir, "cache"),
        GitPath = gitPath ?? "git",
        CommandTimeoutSeconds = timeout,
        AllowedSchemes = ["https", "file"],
    };

    private static GitCall TokenCall(SourcesOptions options) =>
        new(null, SourceLocation.Parse("https://example.com/org/repo.git", "ws", options), new SourceCredentials.HttpsToken("me", Token));

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Build_WithToken_HeaderOnlyInEnvironment_ScopedToHost()
    {
        var options = Options();
        var env = GitEnvironment.Build(options, TokenCall(options), "/x/empty");

        var keyName = env.First(e => e.Value == "http.https://example.com/.extraHeader").Key;
        var value = env[keyName.Replace("KEY", "VALUE", StringComparison.Ordinal)];
        var expected = "Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("me:" + Token));
        Assert.Equal(expected, value);
    }

    /// <summary>
    /// docs/security.md SEC-53: the token and the user name become an <c>Authorization</c> header. A line break in either
    /// must not start a header of its own: both travel inside the Base64 of the Basic value.
    /// </summary>
    [Theory]
    [Trait(TestTraits.Category, TestTraits.Security)]
    [InlineData("me", "tok\r\nX-Injected: 1")]
    [InlineData("me\r\nX-Injected: 1", "tok")]
    [InlineData("me", "tok\nHost: evil.example")]
    [InlineData("me", "tok\0")]
    public void Build_TokenOrUserWithLineBreak_StaysOneHeaderLine(string user, string token)
    {
        var options = Options();
        var call = new GitCall(null, SourceLocation.Parse("https://example.com/org/repo.git", "ws", options), new SourceCredentials.HttpsToken(user, token));

        var header = Configs(GitEnvironment.Build(options, call, "/x/empty"))["http.https://example.com/.extraHeader"]!;

        Assert.DoesNotContain(header, c => char.IsControl(c));
        Assert.StartsWith("Authorization: Basic ", header, StringComparison.Ordinal);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Build_WithoutToken_DisablesHelperAndPrompts()
    {
        var options = Options();
        var env = GitEnvironment.Build(options, new GitCall(null, null, SourceCredentials.None), "/x/empty");

        Assert.Equal("0", env["GIT_TERMINAL_PROMPT"]);
        Assert.Equal("1", env["GIT_CONFIG_NOSYSTEM"]);
        Assert.Equal("/x/empty", env["GIT_CONFIG_GLOBAL"]);
        Assert.Null(env["GIT_ASKPASS"]);
        Assert.Null(env["SSH_ASKPASS"]);
        Assert.Equal("https:file", env["GIT_ALLOW_PROTOCOL"]);
        Assert.Equal("C", env["LC_ALL"]);
        var configs = Configs(env);
        Assert.Equal("", configs["credential.helper"]);
        Assert.Equal("initial", configs["http.followRedirects"]);
        Assert.Equal("false", configs["core.autocrlf"]);
        Assert.DoesNotContain(configs.Keys, k => k.EndsWith(".extraHeader", StringComparison.Ordinal));
    }

    private static Dictionary<string, string?> Configs(IReadOnlyDictionary<string, string?> env)
    {
        var count = int.Parse(env["GIT_CONFIG_COUNT"]!, System.Globalization.CultureInfo.InvariantCulture);
        return Enumerable.Range(0, count).ToDictionary(i => env[$"GIT_CONFIG_KEY_{i}"]!, i => env[$"GIT_CONFIG_VALUE_{i}"]);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Build_InheritedGitVariables_Cleared()
    {
        var options = Options();
        var inherited = new Dictionary<string, string>
        {
            ["GIT_TRACE_CURL"] = "/tmp/trace", ["GIT_TRACE_REDACT"] = "0", ["GIT_CONFIG_PARAMETERS"] = "'x.y'='z'",
            ["GIT_DIR"] = "/elsewhere", ["GIT_SSH_COMMAND"] = "evil", ["PATH"] = "/usr/bin",
        };

        var env = GitEnvironment.Build(options, new GitCall(null, null, SourceCredentials.None), "/x/empty", inherited);

        foreach (var name in new[] { "GIT_TRACE_CURL", "GIT_TRACE_REDACT", "GIT_CONFIG_PARAMETERS", "GIT_DIR", "GIT_SSH_COMMAND" })
            Assert.Null(env[name]);
        Assert.False(env.ContainsKey("PATH"));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Mask_ReplacesTokenUserTokenAndBase64()
    {
        var mask = new SecretMask(new SourceCredentials.HttpsToken("me", Token));
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("me:" + Token));

        var masked = mask.Mask($"a {Token} b me:{Token} c {b64}");

        Assert.DoesNotContain(Token, masked, StringComparison.Ordinal);
        Assert.DoesNotContain(b64, masked, StringComparison.Ordinal);
        Assert.Contains("****", masked, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_MissingBinary_ThrowsGitMissing()
    {
        var runner = new GitRunner(Options(Path.Combine(_dir, "no-such-git")));
        var error = await Assert.ThrowsAsync<SourceException>(() => runner.RunAsync(["--version"], new GitCall(null, null, SourceCredentials.None), Ct));
        Assert.Equal(SourceErrorKind.GitMissing, error.Kind);
    }

    [Fact]
    public async Task Run_SlowGit_ThrowsTimedOut()
    {
        var fake = new FakeGit(_dir) { SleepWhen = "ls-remote", SleepSeconds = 30 };
        var runner = new GitRunner(Options(fake.Write(), timeout: SourcesOptions.MinTimeoutSeconds));
        var started = DateTime.UtcNow;

        var error = await Assert.ThrowsAsync<SourceException>(() =>
            runner.RunAsync(["ls-remote", "https://example.invalid/r"], new GitCall(null, null, SourceCredentials.None), Ct));

        Assert.Equal(SourceErrorKind.TimedOut, error.Kind);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(25));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Run_FailingGit_MessageMaskedAndShortened()
    {
        var fake = new FakeGit(_dir) { FailWhen = "ls-remote", FailStderr = $"fatal: token {Token} " + new string('x', 3000) };
        var options = Options(fake.Write());
        var runner = new GitRunner(options);

        var error = await Assert.ThrowsAsync<SourceException>(() => runner.RunAsync(["ls-remote", "https://example.com/org/repo.git"], TokenCall(options), Ct));

        Assert.Equal(SourceErrorKind.Failed, error.Kind);
        Assert.DoesNotContain(Token, error.Message, StringComparison.Ordinal);
        Assert.True(error.Message.Length < 2200);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Run_TokenCall_NoTokenInArguments()
    {
        var fake = new FakeGit(_dir) { LogEnvironment = true };
        var options = Options(fake.Write());

        await new GitRunner(options).RunAsync(["--version"], TokenCall(options), Ct);

        Assert.DoesNotContain(fake.Calls(), c => c.Contains(Token, StringComparison.Ordinal));
        Assert.Contains(fake.Environment(), e => e.StartsWith("GIT_CONFIG_GLOBAL=", StringComparison.Ordinal));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Run_MachineConfig_Ignored()
    {
        // A HOME whose .gitconfig would rewrite the URL and store credentials: the isolated environment ignores it.
        var home = Directory.CreateDirectory(Path.Combine(_dir, "home")).FullName;
        var repo = GitRepoBuilder.Create(Path.Combine(_dir, "repo"));
        repo.Commit(new Dictionary<string, string> { ["a.txt"] = "a" }, "first");
        File.WriteAllText(Path.Combine(home, ".gitconfig"),
            $"[url \"file:///nonexistent/\"]\n\tinsteadOf = {repo.Url}\n[credential]\n\thelper = store\n");
        var fake = new FakeGit(_dir) { Prelude = $"export HOME='{home}'" };
        var options = Options(fake.Write());

        var output = await new GitRunner(options).RunAsync(["ls-remote", repo.Url], new GitCall(null, null, SourceCredentials.None), Ct);

        Assert.Contains("refs/heads/main", output, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(home, ".git-credentials")));
    }

    [Fact]
    public async Task EnsureVersion_RealGit_Succeeds() => await new GitRunner(Options()).EnsureVersionAsync(Ct);

    [Theory]
    [InlineData("git version 2.31.9", false)]
    [InlineData("git version 2.32.0", true)]
    [InlineData("git version 2.39.5 (Apple Git-154)", true)]
    [InlineData("git version 3.0.0", true)]
    [InlineData("garbage", false)]
    public void IsSupportedVersion(string output, bool expected) => Assert.Equal(expected, GitRunner.IsSupportedVersion(output));
}
