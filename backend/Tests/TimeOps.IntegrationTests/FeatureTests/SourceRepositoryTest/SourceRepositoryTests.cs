using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Credentials;
using TimeOps.Application.Features.SourceRepositories;
using TimeOps.Contracts.SourceRepositories;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.FeatureTests.CredentialTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.Sources;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SourceRepositoryTest;

/// <summary>Source repositories: CRUD, credential picking and test connection against a local fixture repository (file://).</summary>
public sealed class SourceRepositoryTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>, IDisposable
{
    private const string Token = CredentialRequests.Token;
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

    private static CreateSourceRepositoryRequest Public(string name, string url) => new(name, url, null, null);

    private static CreateSourceRepositoryRequest With(string name, string url, Guid credentialId) => new(name, url, "charts", credentialId);

    private static async Task<Guid> TokenCredentialAsync(TestWorkspace ws, string name = "git-token") =>
        (await CredentialRequests.CreateAsync(ws, CredentialRequests.TokenRequest(name))).Id;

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
        Assert.Null(created.CredentialId);
        Assert.Null(created.CredentialName);
        var list = await ApiAssert.Success<IReadOnlyList<SourceRepositoryResponse>>(await ws.Client.GetAsync(Url(ws), Ct));
        Assert.Single(list, r => r.Id == created.Id);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Create_WithTokenCredential_ReturnsCredentialName_NeverTheToken()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var credentialId = await TokenCredentialAsync(ws);
        var response = await PostAsync(ws, With("private", "https://github.com/org/private", credentialId));
        var body = await response.Content.ReadAsStringAsync(Ct);

        var created = await ApiAssert.Success<SourceRepositoryResponse>(response);
        Assert.Equal(credentialId, created.CredentialId);
        Assert.Equal("git-token", created.CredentialName);
        Assert.DoesNotContain(Token, body, StringComparison.Ordinal);
        var listed = Assert.Single(await ApiAssert.Success<IReadOnlyList<SourceRepositoryResponse>>(await ws.Client.GetAsync(Url(ws), Ct)));
        Assert.Equal("git-token", listed.CredentialName);
    }

    [Fact]
    public async Task Create_WithUsernamePasswordCredential_Allowed()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var credential = await CredentialRequests.CreateAsync(ws, CredentialRequests.UsernamePasswordRequest("git-login"));
        var created = await CreateAsync(ws, With("login", "https://github.com/org/login", credential.Id));
        Assert.Equal(credential.Id, created.CredentialId);
    }

    [Fact]
    public async Task Create_SshKeyCredential_ReturnsKindNotSupported()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var credential = await CredentialRequests.CreateAsync(ws, CredentialRequests.SshKeyRequest("deploy-key"));
        await ApiAssert.Error(await PostAsync(ws, With("ssh", "https://github.com/org/ssh", credential.Id)), HttpStatusCode.BadRequest,
            CredentialErrors.Codes.KindNotSupported);
    }

    [Fact]
    public async Task Create_UnknownCredential_ReturnsCredentialNotFound()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await ApiAssert.Error(await PostAsync(ws, With("ghost", "https://github.com/org/ghost", Guid.NewGuid())), HttpStatusCode.NotFound,
            CredentialErrors.Codes.NotFound);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Create_CredentialOfOtherWorkspace_ReturnsCredentialNotFound()
    {
        var owner = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var credentialId = await TokenCredentialAsync(owner);
        await ApiAssert.Error(await PostAsync(other, With("stolen", "https://github.com/org/stolen", credentialId)), HttpStatusCode.NotFound,
            CredentialErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Create_EmptyCredentialId_ReturnsValidationFailed()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await ApiAssert.Error(await PostAsync(ws, With("empty", "https://github.com/org/empty", Guid.Empty)), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Create_WithCredential_AuditHasNoToken()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await CreateAsync(ws, With("audited", "https://github.com/org/audited", await TokenCredentialAsync(ws)));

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
    public async Task Update_SwitchCredential_ReturnsNewName_AndClearsLastTest()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var first = await TokenCredentialAsync(ws, "first");
        var second = await TokenCredentialAsync(ws, "second");
        var (url, _) = Fixture();
        var created = await CreateAsync(ws, With("switch", url, first));
        await ws.Client.PostAsJsonAsync(Url(ws, $"/{created.Id}/test"), new TestSourceRepositoryRequest(null), TestJson.Options, Ct);
        Assert.NotNull((await RowAsync(created.Id)).LastTestedAt);

        var updated = await ApiAssert.Success<SourceRepositoryResponse>(await PutAsync(ws, created.Id,
            new UpdateSourceRepositoryRequest(url, "new description", second)));

        Assert.Equal(second, updated.CredentialId);
        Assert.Equal("second", updated.CredentialName);
        Assert.Null(updated.LastTestOk);
    }

    [Fact]
    public async Task Update_NoCredential_MakesRepositoryPublic()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var created = await CreateAsync(ws, With("clear", "https://github.com/org/clear", await TokenCredentialAsync(ws)));

        var updated = await ApiAssert.Success<SourceRepositoryResponse>(await PutAsync(ws, created.Id,
            new UpdateSourceRepositoryRequest("https://github.com/org/clear", null, null)));

        Assert.Null(updated.CredentialId);
        Assert.Null((await RowAsync(created.Id)).CredentialId);
    }

    [Fact]
    public async Task Update_UnknownCredential_ReturnsCredentialNotFound()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var created = await CreateAsync(ws, Public("pub", "https://github.com/org/pub"));
        await ApiAssert.Error(await PutAsync(ws, created.Id,
                new UpdateSourceRepositoryRequest("https://github.com/org/pub", null, Guid.NewGuid())),
            HttpStatusCode.NotFound, CredentialErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Update_UrlOfAnotherRepository_ReturnsUrlTaken()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await CreateAsync(ws, Public("a", "https://github.com/org/a"));
        var b = await CreateAsync(ws, Public("b", "https://github.com/org/b"));
        await ApiAssert.Error(await PutAsync(ws, b.Id, new UpdateSourceRepositoryRequest("https://github.com/org/a.git", null, null)),
            HttpStatusCode.Conflict, SourceRepositoryErrors.Codes.UrlTaken);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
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
        var created = await CreateAsync(ws, With("missing", new Uri(Path.Combine(_fixtures, "nope")).AbsoluteUri, await TokenCredentialAsync(ws)));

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
            new TestSourceConnectionRequest(url, null, "main"), TestJson.Options, Ct));

        Assert.True(result.Ok);
        Assert.Equal(sha, result.Sha);
    }

    [Fact]
    public async Task TestConnection_WithCredential_Ok()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var (url, sha) = Fixture();

        // file:// ignores the HTTPS login: this proves the credential is loaded and accepted, not that git used it.
        var result = await ApiAssert.Success<SourceTestResponse>(await ws.Client.PostAsJsonAsync(Url(ws, "/test"),
            new TestSourceConnectionRequest(url, await TokenCredentialAsync(ws), null), TestJson.Options, Ct));

        Assert.True(result.Ok);
        Assert.Equal(sha, result.Sha);
    }

    [Fact]
    public async Task TestConnection_WithUsernamePasswordCredential_Ok()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var (url, sha) = Fixture();
        var credential = await CredentialRequests.CreateAsync(ws, CredentialRequests.UsernamePasswordRequest("git-login"));

        var result = await ApiAssert.Success<SourceTestResponse>(await ws.Client.PostAsJsonAsync(Url(ws, "/test"),
            new TestSourceConnectionRequest(url, credential.Id, null), TestJson.Options, Ct));

        Assert.True(result.Ok);
        Assert.Equal(sha, result.Sha);
    }

    [Fact]
    public async Task TestConnection_SshKeyCredential_ReturnsKindNotSupported()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var credential = await CredentialRequests.CreateAsync(ws, CredentialRequests.SshKeyRequest("deploy-key"));
        await ApiAssert.Error(await ws.Client.PostAsJsonAsync(Url(ws, "/test"),
                new TestSourceConnectionRequest("https://github.com/org/x", credential.Id, null), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, CredentialErrors.Codes.KindNotSupported);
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
            new UpdateSourceRepositoryRequest(newUrl, null, null)));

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
