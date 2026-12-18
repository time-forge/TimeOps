using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.ServerFiles;
using TimeOps.Application.Features.Servers;
using TimeOps.Contracts.Audit;
using TimeOps.Contracts.Credentials;
using TimeOps.Contracts.ServerFiles;
using TimeOps.Contracts.Servers;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.ServerFileTest;

public sealed class ServerFileTests(ServerApiFactory api) : IClassFixture<ServerApiFactory>
{
    private const string Home = FakeSftpConnector.Home;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Site(TestWorkspace Ws, ServerDetailResponse Server, string Host)
    {
        public string Url(string route, string query = "") => ServerRequests.ById(Ws, Server.Id) + ServerFileEndpoints.Group + route + query;

        public Task<HttpResponseMessage> PostAsync(string route, object body) =>
            Ws.Client.PostAsJsonAsync(Url(route), body, TestJson.Options, Ct);

        public Task<HttpResponseMessage> ListAsync(string? path = null) =>
            Ws.Client.GetAsync(Url("", path is null ? "" : $"?path={Uri.EscapeDataString(path)}"), Ct);

        public Task<HttpResponseMessage> DownloadAsync(string path, string route = ServerFileEndpoints.Content) =>
            Ws.Client.GetAsync(Url(route, $"?path={Uri.EscapeDataString(path)}"), Ct);

        public Task<HttpResponseMessage> UploadAsync(string directory, string name, string content, bool overwrite = false) =>
            Ws.Client.PutAsync(Url(ServerFileEndpoints.Content,
                $"?directory={Uri.EscapeDataString(directory)}&name={Uri.EscapeDataString(name)}&overwrite={(overwrite ? "true" : "false")}"),
                new ByteArrayContent(Encoding.UTF8.GetBytes(content)), Ct);
    }

    private async Task<Site> SiteAsync(string prefix = "files")
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = ServerRequests.NewHost(prefix);
        return new Site(ws, await ServerRequests.CreateAsync(ws, ServerRequests.Create(host)), host);
    }

    private static async Task<IReadOnlyList<AuditEventResponse>> AuditAsync(Site site) =>
        (await ApiAssert.Success<AuditEventPageResponse>(await site.Ws.Client.GetAsync(site.Ws.Url(AuditEndpoints.Group), Ct)))
        .Items.Where(e => e.Action.StartsWith("server.file", StringComparison.Ordinal) || e.Action.StartsWith("server.directory", StringComparison.Ordinal)).ToList();

    [Fact]
    public async Task List_StartsAtHome_FoldersFirst_AndReusesTheSession()
    {
        var site = await SiteAsync();
        var files = api.Sftp.Files(site.Host);
        files[$"{Home}/a.txt"] = "hello"u8.ToArray();
        files[$"{Home}/B.txt"] = [];
        files[$"{Home}/zoo"] = null;

        var home = await ApiAssert.Success<ServerDirectoryResponse>(await site.ListAsync());
        var same = await ApiAssert.Success<ServerDirectoryResponse>(await site.ListAsync($"{Home}/zoo/.."));

        Assert.Equal((Home, Home, false), (home.Path, home.HomePath, home.Truncated));
        Assert.Equal(["zoo", "a.txt", "B.txt"], home.Entries.Select(e => e.Name));
        Assert.Equal((ServerFileKind.File, 5L), (home.Entries[1].Kind, home.Entries[1].Size));
        Assert.Equal(Home, same.Path);
        Assert.Single(api.Sftp.SessionsOf(site.Host));
    }

    [Fact]
    public async Task List_Failures()
    {
        var site = await SiteAsync();
        api.Sftp.Files(site.Host)[$"{Home}/file"] = [];

        await ApiAssert.Error(await site.ListAsync("relative"), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await site.ListAsync("/nope"), HttpStatusCode.NotFound, ServerFileErrors.Codes.NotFound);
        await ApiAssert.Error(await site.ListAsync($"{Home}/file"), HttpStatusCode.BadRequest, ServerFileErrors.Codes.NotADirectory);
        var denied = await ApiAssert.Error(await site.ListAsync(FakeSftpConnector.Denied), HttpStatusCode.Forbidden, ServerFileErrors.Codes.PermissionDenied);
        Assert.Contains(ServerRequests.Username, denied.Message, StringComparison.Ordinal);

        var without = await SiteAsync("nosftp");
        await ApiAssert.Error(await without.ListAsync(), HttpStatusCode.BadGateway, ServerFileErrors.Codes.SftpUnavailable);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task ServerOfAnotherWorkspace_IsNotFound_OnEveryRoute()
    {
        var site = await SiteAsync();
        api.Sftp.Files(site.Host)[$"{Home}/file"] = [1];
        var other = site with { Ws = await TestWorkspace.CreateAsync(api) };

        HttpResponseMessage[] answers =
        [
            await other.ListAsync(),
            await other.PostAsync(ServerFileEndpoints.Directories, new CreateServerDirectoryRequest($"{Home}/new")),
            await other.PostAsync(ServerFileEndpoints.Rename, new RenameServerFileRequest($"{Home}/file", "b")),
            await other.PostAsync(ServerFileEndpoints.Delete, new DeleteServerFileRequest($"{Home}/file", false)),
            await other.DownloadAsync($"{Home}/file"),
            await other.DownloadAsync($"{Home}/file", ServerFileEndpoints.CheckDownload),
            await other.UploadAsync(Home, "new", "x"),
        ];

        foreach (var answer in answers) await ApiAssert.Error(answer, HttpStatusCode.NotFound, ServerErrors.Codes.NotFound);
        Assert.Empty(api.Sftp.SessionsOf(site.Host));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task WithoutSignIn_IsUnauthorized()
    {
        var site = await SiteAsync();
        var anonymous = api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(site.Url(""), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(site.Url(ServerFileEndpoints.Content, "?path=/a"), Ct)).StatusCode);
    }

    [Fact]
    public async Task CreateRenameDelete_AreAudited()
    {
        var site = await SiteAsync();
        var files = api.Sftp.Files(site.Host);

        Assert.Equal(HttpStatusCode.NoContent, (await site.PostAsync(ServerFileEndpoints.Directories, new CreateServerDirectoryRequest($"{Home}/new/"))).StatusCode);
        await ApiAssert.Error(await site.PostAsync(ServerFileEndpoints.Directories, new CreateServerDirectoryRequest($"{Home}/new")),
            HttpStatusCode.Conflict, ServerFileErrors.Codes.Exists);
        Assert.Equal(HttpStatusCode.NoContent, (await site.PostAsync(ServerFileEndpoints.Rename, new RenameServerFileRequest($"{Home}/new", "app"))).StatusCode);
        files[$"{Home}/app/x"] = [];
        await ApiAssert.Error(await site.PostAsync(ServerFileEndpoints.Delete, new DeleteServerFileRequest($"{Home}/app", false)),
            HttpStatusCode.Conflict, ServerFileErrors.Codes.DirectoryNotEmpty);
        Assert.Equal(HttpStatusCode.NoContent, (await site.PostAsync(ServerFileEndpoints.Delete, new DeleteServerFileRequest($"{Home}/app", true))).StatusCode);

        Assert.DoesNotContain(files.Keys, k => k.StartsWith($"{Home}/", StringComparison.Ordinal));
        var events = await AuditAsync(site);
        Assert.Equal(["server.file.delete", "server.file.rename", "server.directory.create"], events.Select(e => e.Action));
        Assert.All(events, e => Assert.Equal(site.Server.Id.ToString(), e.TargetKey));
    }

    [Fact]
    public async Task Rename_OntoAnotherEntry_NamesTheOneInTheWay()
    {
        var site = await SiteAsync();
        api.Sftp.Files(site.Host)[$"{Home}/a"] = [];
        api.Sftp.Files(site.Host)[$"{Home}/b"] = [];

        var error = await ApiAssert.Error(await site.PostAsync(ServerFileEndpoints.Rename, new RenameServerFileRequest($"{Home}/a", "b")),
            HttpStatusCode.Conflict, ServerFileErrors.Codes.Exists);
        Assert.Contains($"{Home}/b", error.Message, StringComparison.Ordinal);
        await ApiAssert.Error(await site.PostAsync(ServerFileEndpoints.Rename, new RenameServerFileRequest($"{Home}/a", "../b")),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/home/..")]
    [InlineData(Home)]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Delete_RootOrHome_IsRefused(string path)
    {
        var site = await SiteAsync();
        await ApiAssert.Error(await site.PostAsync(ServerFileEndpoints.Delete, new DeleteServerFileRequest(path, true)),
            HttpStatusCode.BadRequest, ServerFileErrors.Codes.Protected);
        Assert.Contains(Home, api.Sftp.Files(site.Host).Keys);
    }

    /// <summary>
    /// docs/security.md SEC-53: a file on the server may be named with a line break; its name goes into
    /// <c>Content-Disposition</c>. It must stay inside that header (encoded), never start a header of its own.
    /// </summary>
    [Theory]
    [Trait(TestTraits.Category, TestTraits.Security)]
    [InlineData("a\r\nSet-Cookie: x=1")]
    [InlineData("a\nX-Injected: 1")]
    [InlineData("a\"; filename=evil.html")]
    public async Task Download_NameWithLineBreakOrQuote_StaysInsideTheHeader(string name)
    {
        var site = await SiteAsync();
        await site.ListAsync();
        api.Sftp.Files(site.Host)[$"{Home}/{name}"] = Encoding.UTF8.GetBytes("x");

        using var download = await site.DownloadAsync($"{Home}/{name}");

        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.False(download.Headers.Contains("Set-Cookie") || download.Headers.Contains("X-Injected"));
        Assert.Equal(name, download.Content.Headers.ContentDisposition!.FileNameStar);
    }

    [Fact]
    public async Task UploadThenDownload_RoundTrips_OnConnectionsOfTheirOwn()
    {
        var site = await SiteAsync();
        await site.ListAsync();

        Assert.False((await ApiAssert.Success<UploadServerFileResponse>(await site.UploadAsync(Home, "ghi chú.html", "<b>hi</b>"))).Replaced);
        await ApiAssert.Error(await site.UploadAsync(Home, "ghi chú.html", "x"), HttpStatusCode.Conflict, ServerFileErrors.Codes.Exists);
        Assert.True((await ApiAssert.Success<UploadServerFileResponse>(await site.UploadAsync(Home, "ghi chú.html", "<b>new</b>", overwrite: true))).Replaced);
        Assert.Equal(HttpStatusCode.NoContent, (await site.DownloadAsync($"{Home}/ghi chú.html", ServerFileEndpoints.CheckDownload)).StatusCode);

        using var download = await site.DownloadAsync($"{Home}/ghi chú.html");
        Assert.Equal("<b>new</b>", await download.Content.ReadAsStringAsync(Ct));
        Assert.Equal("application/octet-stream", download.Content.Headers.ContentType!.MediaType);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal("ghi chú.html", download.Content.Headers.ContentDisposition.FileNameStar);
        Assert.Equal(10, download.Content.Headers.ContentLength);

        var sessions = api.Sftp.SessionsOf(site.Host);
        Assert.Equal([false, true, true, true, true], sessions.Select(s => s.Disposed));
        Assert.Equal(["server.file.download", "server.file.upload", "server.file.upload"], (await AuditAsync(site)).Select(e => e.Action));
    }

    [Fact]
    public async Task Download_Failures_AreErrors_AndCloseTheConnection()
    {
        var site = await SiteAsync();
        await ApiAssert.Error(await site.DownloadAsync(Home), HttpStatusCode.BadRequest, ServerFileErrors.Codes.NotAFile);
        await ApiAssert.Error(await site.DownloadAsync($"{Home}/nope"), HttpStatusCode.NotFound, ServerFileErrors.Codes.NotFound);
        Assert.All(api.Sftp.SessionsOf(site.Host), s => Assert.True(s.Disposed));
        Assert.Empty(await AuditAsync(site));
    }

    [Fact]
    public async Task LostSession_IsReplacedByTheNextRequest()
    {
        var site = await SiteAsync();
        await site.ListAsync();
        Assert.Single(api.Sftp.SessionsOf(site.Host)).FailNext = true;

        await ApiAssert.Error(await site.ListAsync(), HttpStatusCode.BadGateway, ServerErrors.Codes.ConnectionFailed);
        await ApiAssert.Success<ServerDirectoryResponse>(await site.ListAsync());

        Assert.Equal([true, false], api.Sftp.SessionsOf(site.Host).Select(s => s.Disposed));
    }

    [Fact]
    public async Task ChangedCredential_IsUsedByTheNextRequest()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = ServerRequests.NewHost("files");
        var site = new Site(ws, await ServerRequests.CreateAsync(ws, ServerRequests.Create(host, credentialName: "shared login")), host);
        await site.ListAsync();

        var credential = Assert.Single(await ApiAssert.Success<List<CredentialResponse>>(await ws.Client.GetAsync(ws.Url(CredentialEndpoints.Group), Ct)),
            c => c.Name == "shared login");
        var update = await ws.Client.PutAsJsonAsync(ws.Url($"{CredentialEndpoints.Group}/{credential.Id}"),
            new UpdateCredentialRequest(null, ServerRequests.Username, "Another-Passw0rd!", null, null, null), TestJson.Options, Ct);
        Assert.True(update.IsSuccessStatusCode, await update.Content.ReadAsStringAsync(Ct));
        await site.ListAsync();
        await site.ListAsync();

        Assert.Equal(2, api.Sftp.SessionsOf(host).Count);
    }

    [Fact]
    public async Task IdleSession_IsClosed()
    {
        var site = await SiteAsync();
        await site.ListAsync();

        await api.Services.GetRequiredService<IServerFileSessions>().CloseIdleAsync(DateTime.UtcNow.AddMinutes(1));

        Assert.True(Assert.Single(api.Sftp.SessionsOf(site.Host)).Disposed);
        await ApiAssert.Success<ServerDirectoryResponse>(await site.ListAsync());
    }
}
