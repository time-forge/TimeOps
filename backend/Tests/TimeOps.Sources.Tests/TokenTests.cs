using System.Text;
using TimeOps.Security.Tests;
using TimeOps.Sources.Tests.Support;
using Xunit;

namespace TimeOps.Sources.Tests;

/// <summary>End to end over smart HTTP with a server that requires a token.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class TokenTests : IAsyncLifetime
{
    private const string Token = "glpat-s3cr3tT0kenValue42";
    private const string Username = "oauth2";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _dir = Directory.CreateTempSubdirectory("timeops-token").FullName;
    private HttpGitServer _server = null!;
    private FakeGit _fake = null!;
    private string _sha = "";

    private static string Basic(string user, string token) => "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{token}"));

    public ValueTask InitializeAsync()
    {
        var projects = Directory.CreateDirectory(Path.Combine(_dir, "projects")).FullName;
        var repo = GitRepoBuilder.Create(Path.Combine(projects, "repo"));
        _sha = repo.Commit(new Dictionary<string, string> { ["chart/Chart.yaml"] = "name: app" }, "chart");
        _server = new HttpGitServer(projects, Basic(Username, Token));
        _fake = new FakeGit(Directory.CreateDirectory(Path.Combine(_dir, "fake")).FullName);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _server.DisposeAsync();
        Directory.Delete(_dir, recursive: true);
    }

    private SourcesOptions Options() => new()
    {
        CacheDirectory = Path.Combine(_dir, "cache"),
        AllowedSchemes = ["http"],
        GitPath = _fake.Write(),
        CommandTimeoutSeconds = 30,
    };

    private (GitSources Sources, SourceLocation Source) Create()
    {
        var options = Options();
        return (new GitSources(options, TimeProvider.System), SourceLocation.Parse(_server.UrlOf("repo"), "ws", options));
    }

    private static SourceCredentials TokenOf(string token) => new SourceCredentials.HttpsToken(Username, token);

    [Fact]
    public async Task Resolve_RightToken_Succeeds()
    {
        var (sources, source) = Create();
        Assert.Equal(_sha, (await sources.ResolveAsync(source, TokenOf(Token), "main", Ct)).Sha);
    }

    [Fact]
    public async Task Checkout_RightToken_Succeeds()
    {
        var (sources, source) = Create();
        await using var snapshot = await sources.CheckoutAsync(source, TokenOf(Token), new ResolvedRevision(_sha, null),
            new CheckoutOptions("chart"), new WorkOwner("app-run", Guid.NewGuid()), Ct);

        Assert.Equal("name: app", File.ReadAllText(Path.Combine(snapshot.RootPath, "Chart.yaml")));
    }

    [Fact]
    public async Task Resolve_WrongToken_ThrowsAuthenticationFailed()
    {
        var (sources, source) = Create();
        var error = await Assert.ThrowsAsync<SourceException>(() => sources.ResolveAsync(source, TokenOf("wrong-token-value"), "main", Ct));
        Assert.Equal(SourceErrorKind.AuthenticationFailed, error.Kind);
    }

    [Fact]
    public async Task Resolve_NoToken_ThrowsAuthenticationFailed()
    {
        var (sources, source) = Create();
        var error = await Assert.ThrowsAsync<SourceException>(() => sources.ResolveAsync(source, SourceCredentials.None, "main", Ct));
        Assert.Equal(SourceErrorKind.AuthenticationFailed, error.Kind);
    }

    [Fact]
    public async Task TokenNeverLeaks()
    {
        var (sources, source) = Create();
        var wrong = Token + "x";
        var error = await Assert.ThrowsAsync<SourceException>(() =>
            sources.CheckoutAsync(source, TokenOf(wrong), new ResolvedRevision(_sha, null), new CheckoutOptions(), new WorkOwner("app-run", Guid.NewGuid()), Ct));
        await using (await sources.CheckoutAsync(source, TokenOf(Token), new ResolvedRevision(_sha, null), new CheckoutOptions(),
            new WorkOwner("app-run", Guid.NewGuid()), Ct))
        {
            var forms = new[] { Token, Basic(Username, Token)[6..], Basic(Username, wrong)[6..] };
            Assert.DoesNotContain(forms, f => error.Message.Contains(f, StringComparison.Ordinal) || error.ToString().Contains(f, StringComparison.Ordinal));
            Assert.DoesNotContain(_fake.Calls(), c => forms.Any(f => c.Contains(f, StringComparison.Ordinal)));
            foreach (var file in Directory.EnumerateFiles(Path.Combine(_dir, "cache"), "*", SearchOption.AllDirectories))
            {
                var content = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(file, Ct));
                Assert.DoesNotContain(forms, f => content.Contains(f, StringComparison.Ordinal));
            }
        }
    }
}
