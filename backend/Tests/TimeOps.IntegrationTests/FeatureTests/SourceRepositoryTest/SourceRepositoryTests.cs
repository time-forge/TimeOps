using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.SourceRepositories;
using TimeOps.Contracts.SourceRepositories;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.Sources;
using Xunit;
using SourceAuthType = TimeOps.Contracts.SourceRepositories.SourceAuthType;

namespace TimeOps.IntegrationTests.FeatureTests.SourceRepositoryTest;

/// <summary>Source repositories: CRUD, token handling and test connection against a local fixture repository (file://).</summary>
public sealed class SourceRepositoryTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>, IDisposable
{
    private const string Token = "ghp_integrationT0kenValue";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _fixtures = Directory.CreateTempSubdirectory("timeops-source-fixture").FullName;

    public void Dispose() => Directory.Delete(_fixtures, recursive: true);

    private static string Url(TestWorkspace ws, string suffix = "") => ws.Url(SourceRepositoryEndpoints.Group + suffix);

    /// <summary>A repository with one commit on main; returns its file:// URL and the commit SHA.</summary>
    private (string Url, string Sha) Fixture()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_fixtures, Guid.NewGuid().ToString("N"))).FullName;
        Git(dir, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(dir, "Chart.yaml"), "name: app");
        Git(dir, "add", "-A");
        Git(dir, "-c", "user.name=t", "-c", "user.email=t@example.com", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "first");
        return (new Uri(dir).AbsoluteUri, Git(dir, "rev-parse", "HEAD").Trim());
    }

    private static string Git(string dir, params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output;
    }

    private static CreateSourceRepositoryRequest Public(string name, string url) => new(name, url, null, SourceAuthType.None, null, null);

    private static CreateSourceRepositoryRequest WithToken(string name, string url) => new(name, url, "charts", SourceAuthType.Token, "", Token);

    private static Task<HttpResponseMessage> PostAsync(TestWorkspace ws, CreateSourceRepositoryRequest request) =>
        ws.Client.PostAsJsonAsync(Url(ws), request, TestJson.Options, Ct);

    private static async Task<SourceRepositoryResponse> CreateAsync(TestWorkspace ws, CreateSourceRepositoryRequest request) =>
        await ApiAssert.Success<SourceRepositoryResponse>(await PostAsync(ws, request));

    private static Task<HttpResponseMessage> PutAsync(TestWorkspace ws, Guid id, UpdateSourceRepositoryRequest request) =>
        ws.Client.PutAsJsonAsync(Url(ws, $"/{id}"), request, TestJson.Options, Ct);

    private async Task<SourceRepository> RowAsync(Guid id)
    {
        using var scope = api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<SourceRepository>().AsNoTracking().SingleAsync(r => r.Id == id, Ct);
    }

    [Fact]
    public async Task Create_Public_ReturnsRepository()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var created = await CreateAsync(ws, Public("charts", "https://github.com/org/charts.git"));

        Assert.Equal("charts", created.Name);
        Assert.Equal(SourceAuthType.None, created.AuthType);
        Assert.False(created.HasToken);
        var list = await ApiAssert.Success<IReadOnlyList<SourceRepositoryResponse>>(await ws.Client.GetAsync(Url(ws), Ct));
        Assert.Single(list, r => r.Id == created.Id);
    }

    [Fact]
    public async Task Create_WithToken_StoredEncrypted_NeverReturned()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var response = await PostAsync(ws, WithToken("private", "https://github.com/org/private"));
        var body = await response.Content.ReadAsStringAsync(Ct);

        var created = await ApiAssert.Success<SourceRepositoryResponse>(response);
        Assert.True(created.HasToken);
        Assert.DoesNotContain(Token, body, StringComparison.Ordinal);
        var row = await RowAsync(created.Id);
        Assert.NotNull(row.TokenCiphertext);
        Assert.DoesNotContain(Token, row.TokenCiphertext, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_WithToken_AuditHasNoToken()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await CreateAsync(ws, WithToken("audited", "https://github.com/org/audited"));

        using var scope = api.Services.CreateScope();
        var events = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<AuditEvent>().AsNoTracking()
            .Where(e => e.WorkspaceId == ws.Id && e.Action == AuditActions.SourceRepositoryCreate).ToListAsync(Ct);
        var created = Assert.Single(events);
        Assert.DoesNotContain(Token, created.Details ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_DuplicateName_ReturnsConflict()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await CreateAsync(ws, Public("dup", "https://github.com/org/a"));
        await ApiAssert.Error(await PostAsync(ws, Public("dup", "https://github.com/org/b")), HttpStatusCode.Conflict,
            SourceRepositoryErrors.Codes.NameTaken);
    }

    [Fact]
    public async Task Create_SameUrlOtherSpelling_ReturnsUrlTaken()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await CreateAsync(ws, Public("one", "https://github.com/org/repo.git"));
        await ApiAssert.Error(await PostAsync(ws, Public("two", "https://GitHub.com/org/repo/")), HttpStatusCode.Conflict,
            SourceRepositoryErrors.Codes.UrlTaken);
    }

    [Fact]
    public async Task Create_SameUrlOtherWorkspace_Allowed()
    {
        var a = await TestWorkspace.CreateAsync(api);
        var b = await TestWorkspace.CreateAsync(api);
        await CreateAsync(a, Public("repo", "https://github.com/org/shared"));
        await CreateAsync(b, Public("repo", "https://github.com/org/shared"));
    }

    [Theory]
    [InlineData("http://github.com/org/repo")]
    [InlineData("ssh://git@github.com/org/repo")]
    [InlineData("https://user:pw@github.com/org/repo")]
    [InlineData("not a url")]
    public async Task Create_InvalidUrl_ReturnsUrlInvalid(string url)
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await ApiAssert.Error(await PostAsync(ws, Public("bad", url)), HttpStatusCode.BadRequest, SourceRepositoryErrors.Codes.UrlInvalid);
    }

    [Fact]
    public async Task Create_InvalidName_ReturnsValidationFailed()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await ApiAssert.Error(await PostAsync(ws, Public("Bad Name", "https://github.com/org/x")), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task Create_TokenAuthWithoutToken_ReturnsTokenRequired()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await ApiAssert.Error(await PostAsync(ws, new CreateSourceRepositoryRequest("t", "https://github.com/org/t", null, SourceAuthType.Token, null, null)),
            HttpStatusCode.BadRequest, SourceRepositoryErrors.Codes.TokenRequired);
    }

    [Fact]
    public async Task Update_TokenNull_KeepsToken()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var created = await CreateAsync(ws, WithToken("keep", "https://github.com/org/keep"));
        var before = (await RowAsync(created.Id)).TokenCiphertext;

        var updated = await ApiAssert.Success<SourceRepositoryResponse>(await PutAsync(ws, created.Id,
            new UpdateSourceRepositoryRequest("https://github.com/org/keep", "new description", SourceAuthType.Token, "me", null)));

        Assert.True(updated.HasToken);
        Assert.Equal("me", updated.Username);
        Assert.Equal(before, (await RowAsync(created.Id)).TokenCiphertext);
    }

    [Fact]
    public async Task Update_NewToken_ReplacesToken()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var created = await CreateAsync(ws, WithToken("replace", "https://github.com/org/replace"));
        var before = (await RowAsync(created.Id)).TokenCiphertext;

        await ApiAssert.Success<SourceRepositoryResponse>(await PutAsync(ws, created.Id,
            new UpdateSourceRepositoryRequest("https://github.com/org/replace", null, SourceAuthType.Token, null, "other-token")));

        Assert.NotEqual(before, (await RowAsync(created.Id)).TokenCiphertext);
    }

    [Fact]
    public async Task Update_AuthNone_ClearsToken()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var created = await CreateAsync(ws, WithToken("clear", "https://github.com/org/clear"));

        var updated = await ApiAssert.Success<SourceRepositoryResponse>(await PutAsync(ws, created.Id,
            new UpdateSourceRepositoryRequest("https://github.com/org/clear", null, SourceAuthType.None, "ignored", null)));

        Assert.False(updated.HasToken);
        Assert.Null(updated.Username);
        Assert.Null((await RowAsync(created.Id)).TokenCiphertext);
    }

    [Fact]
    public async Task Update_TokenAuthWithoutStoredToken_ReturnsTokenRequired()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var created = await CreateAsync(ws, Public("pub", "https://github.com/org/pub"));
        await ApiAssert.Error(await PutAsync(ws, created.Id,
                new UpdateSourceRepositoryRequest("https://github.com/org/pub", null, SourceAuthType.Token, null, null)),
            HttpStatusCode.BadRequest, SourceRepositoryErrors.Codes.TokenRequired);
    }

    [Fact]
    public async Task Update_UrlOfAnotherRepository_ReturnsUrlTaken()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await CreateAsync(ws, Public("a", "https://github.com/org/a"));
        var b = await CreateAsync(ws, Public("b", "https://github.com/org/b"));
        await ApiAssert.Error(await PutAsync(ws, b.Id, new UpdateSourceRepositoryRequest("https://github.com/org/a.git", null, SourceAuthType.None, null, null)),
            HttpStatusCode.Conflict, SourceRepositoryErrors.Codes.UrlTaken);
    }

    [Fact]
    public async Task Get_OtherWorkspace_ReturnsNotFound()
    {
        var owner = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var created = await CreateAsync(owner, Public("mine", "https://github.com/org/mine"));
        await ApiAssert.Error(await other.Client.GetAsync(Url(other, $"/{created.Id}"), Ct), HttpStatusCode.NotFound,
            SourceRepositoryErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Test_Fixture_OkWithShaAndRecorded()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var (url, sha) = Fixture();
        var created = await CreateAsync(ws, Public("fixture", url));

        var result = await ApiAssert.Success<SourceTestResponse>(await ws.Client.PostAsJsonAsync(Url(ws, $"/{created.Id}/test"),
            new TestSourceRepositoryRequest(null), TestJson.Options, Ct));

        Assert.True(result.Ok);
        Assert.Equal(sha, result.Sha);
        Assert.Equal("refs/heads/main", result.Ref);
        var saved = await ApiAssert.Success<SourceRepositoryResponse>(await ws.Client.GetAsync(Url(ws, $"/{created.Id}"), Ct));
        Assert.True(saved.LastTestOk);
        Assert.Equal(sha, saved.LastTestSha);
    }

    [Fact]
    public async Task Test_UnknownBranch_ReturnsOkFalseRevisionNotFound()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var created = await CreateAsync(ws, Public("fixture", Fixture().Url));

        var result = await ApiAssert.Success<SourceTestResponse>(await ws.Client.PostAsJsonAsync(Url(ws, $"/{created.Id}/test"),
            new TestSourceRepositoryRequest("nope"), TestJson.Options, Ct));

        Assert.False(result.Ok);
        Assert.Equal("revision_not_found", result.Error!.Kind);
        Assert.False((await RowAsync(created.Id)).LastTestOk);
    }

    [Fact]
    public async Task Test_MissingRepository_ReturnsOkFalse()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var created = await CreateAsync(ws, WithToken("missing", new Uri(Path.Combine(_fixtures, "nope")).AbsoluteUri));

        var result = await ApiAssert.Success<SourceTestResponse>(await ws.Client.PostAsJsonAsync(Url(ws, $"/{created.Id}/test"),
            new TestSourceRepositoryRequest(null), TestJson.Options, Ct));

        Assert.False(result.Ok);
        Assert.Equal("repository_not_found", result.Error!.Kind);
        Assert.DoesNotContain(Token, result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TestConnection_UnsavedForm_Ok()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var (url, sha) = Fixture();

        var result = await ApiAssert.Success<SourceTestResponse>(await ws.Client.PostAsJsonAsync(Url(ws, "/test"),
            new TestSourceConnectionRequest(url, SourceAuthType.None, null, null, "main", null), TestJson.Options, Ct));

        Assert.True(result.Ok);
        Assert.Equal(sha, result.Sha);
    }

    [Fact]
    public async Task TestConnection_TokenAuthWithoutToken_ReturnsTokenRequired()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await ApiAssert.Error(await ws.Client.PostAsJsonAsync(Url(ws, "/test"),
                new TestSourceConnectionRequest("https://github.com/org/x", SourceAuthType.Token, null, null, null, null), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, SourceRepositoryErrors.Codes.TokenRequired);
    }

    [Fact]
    public async Task TestConnection_SavedTokenWithOtherUrl_ReturnsTokenRequired()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var saved = await CreateAsync(ws, WithToken("guarded", "https://github.com/org/guarded"));

        // The stored token must never be sent to a URL other than the repository's own.
        await ApiAssert.Error(await ws.Client.PostAsJsonAsync(Url(ws, "/test"),
                new TestSourceConnectionRequest(Fixture().Url, SourceAuthType.Token, null, null, null, saved.Id), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, SourceRepositoryErrors.Codes.TokenRequired);
    }

    /// <summary>Fetches the repository once so its cache entry exists; returns the entry's directory.</summary>
    private async Task<string> CacheAsync(TestWorkspace ws, string url, string sha)
    {
        var options = api.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<SourcesOptions>>().Value;
        var location = SourceLocation.Parse(url, ws.Id.ToString(), options);
        await using (await api.Services.GetRequiredService<ISourceFetcher>().CheckoutAsync(location, SourceCredentials.None,
            new ResolvedRevision(sha, null), new CheckoutOptions(), new WorkOwner("test", Guid.NewGuid()), Ct))
        {
        }
        return Path.Combine(options.CacheDirectory, "repos", location.CacheKey);
    }

    [Fact]
    public async Task Update_UrlChanged_RemovesOldCacheEntryOnly()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var (oldUrl, oldSha) = Fixture();
        var (newUrl, newSha) = Fixture();
        var created = await CreateAsync(ws, Public("moving", oldUrl));
        var oldEntry = await CacheAsync(ws, oldUrl, oldSha);
        var newEntry = await CacheAsync(ws, newUrl, newSha);

        await ApiAssert.Success<SourceRepositoryResponse>(await PutAsync(ws, created.Id,
            new UpdateSourceRepositoryRequest(newUrl, null, SourceAuthType.None, null, null)));

        Assert.False(Directory.Exists(oldEntry));
        Assert.True(Directory.Exists(newEntry));
    }

    [Fact]
    public async Task Delete_RemovesRowAndCacheEntry()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var (url, sha) = Fixture();
        var created = await CreateAsync(ws, Public("cached", url));
        var options = api.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<SourcesOptions>>().Value;
        var location = SourceLocation.Parse(url, ws.Id.ToString(), options);
        await using (await api.Services.GetRequiredService<ISourceFetcher>().CheckoutAsync(location, SourceCredentials.None,
            new ResolvedRevision(sha, null), new CheckoutOptions(), new WorkOwner("test", Guid.NewGuid()), Ct))
        {
        }
        var cacheEntry = Path.Combine(options.CacheDirectory, "repos", location.CacheKey);
        Assert.True(Directory.Exists(cacheEntry));

        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync(Url(ws, $"/{created.Id}"), Ct)).StatusCode);

        Assert.False(Directory.Exists(cacheEntry));
        await ApiAssert.Error(await ws.Client.GetAsync(Url(ws, $"/{created.Id}"), Ct), HttpStatusCode.NotFound, SourceRepositoryErrors.Codes.NotFound);
    }
}
