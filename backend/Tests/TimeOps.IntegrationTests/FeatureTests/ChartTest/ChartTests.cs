using System.Net;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Features.Charts;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Charts;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.Kubernetes.Charts;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.ChartTest;

/// <summary>The Charts page Api over a fake repository reader. Each test uses its own repository URL (shared cache).</summary>
public sealed class ChartTests(ChartApiFactory api) : IClassFixture<ChartApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTime Now = new(2026, 11, 23, 8, 0, 0, DateTimeKind.Utc);

    private static string NewRepo() => $"https://charts-{Guid.NewGuid():N}.example.com/stable";

    private static ChartVersionInfo Version(string version, string? appVersion = null, bool deprecated = false, string url = "") =>
        new(version, appVersion, $"desc {version}", "2026-11-01T00:00:00Z", deprecated, null, "https://home.example.com", null,
            ["https://src.example.com"], ["db"], [new ChartMaintainer("team", "team@example.com", null)],
            [url == "" ? $"web-{version}.tgz" : url]);

    private string Url(TestWorkspace ws, string relative) => ws.Url(ChartEndpoints.Group + relative);

    private void Serve(string repo, string? etag = "\"v1\"") =>
        // As the engine returns them: charts by name, versions newest first.
        api.Charts.Indexes[repo] = ([
            new ChartEntry("old", [Version("0.1.0", deprecated: true)]),
            new ChartEntry("web", [Version("2.0.0-rc.1", "9"), Version("1.10.0", "8"), Version("1.9.0", "7")]),
        ], etag);

    [Fact]
    public async Task List_ReadsIndexOnce_ThenCache_RefreshRevalidatesWithETag()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var repo = NewRepo();
        Serve(repo);
        var url = Url(ws, $"?repo={Uri.EscapeDataString(repo + "/")}");

        var list = await ApiAssert.Success<ChartListResponse>(await ws.Client.GetAsync(url, Ct));
        await ApiAssert.Success<ChartListResponse>(await ws.Client.GetAsync(url, Ct));

        Assert.Equal(repo, list.RepoUrl);
        Assert.Equal(["old", "web"], list.Charts.Select(c => c.Name));
        var web = list.Charts[1];
        Assert.Equal(("1.10.0", "8", 3, false), (web.LatestVersion, web.LatestAppVersion, web.VersionCount, web.Deprecated));
        Assert.True(list.Charts[0].Deprecated);
        Assert.Single(api.Charts.IndexReads, r => r.Url == repo);

        await ApiAssert.Success<ChartListResponse>(await ws.Client.GetAsync(url + "&refresh=true", Ct));
        Assert.Equal([(repo, null), (repo, "\"v1\"")], api.Charts.IndexReads.Where(r => r.Url == repo));
    }

    [Fact]
    public async Task Detail_LatestStable_ByDefault_ReadsFilesOfThatVersion_AndCachesThem()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var repo = NewRepo();
        Serve(repo);
        api.Charts.Files[$"{repo}/web-1.10.0.tgz"] = new ChartFiles("# Web", false, "replicaCount: 1\n", true);

        var detail = await ApiAssert.Success<ChartDetailResponse>(
            await ws.Client.GetAsync(Url(ws, $"/web?repo={Uri.EscapeDataString(repo)}"), Ct));
        await ApiAssert.Success<ChartDetailResponse>(await ws.Client.GetAsync(Url(ws, $"/web?repo={Uri.EscapeDataString(repo)}&version=1.10.0"), Ct));

        Assert.Equal(("1.10.0", "8", "# Web", "replicaCount: 1\n", true), (detail.Version, detail.AppVersion, detail.Readme, detail.Values, detail.ValuesTruncated));
        Assert.Equal(["2.0.0-rc.1", "1.10.0", "1.9.0"], detail.Versions.Select(v => v.Version));
        Assert.True(detail.Versions[0].Prerelease);
        Assert.Equal("team", Assert.Single(detail.Maintainers).Name);
        Assert.Single(api.Charts.FileReads, u => u == $"{repo}/web-1.10.0.tgz");

        var rc = await ApiAssert.Success<ChartDetailResponse>(
            await ws.Client.GetAsync(Url(ws, $"/web?repo={Uri.EscapeDataString(repo)}&version=2.0.0-rc.1"), Ct));
        Assert.Equal(("2.0.0-rc.1", null), (rc.Version, rc.Readme));
    }

    [Fact]
    public async Task Detail_UnknownChartOrVersion_IsNotFound()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var repo = Uri.EscapeDataString(NewRepo());
        Serve(Uri.UnescapeDataString(repo));

        await ApiAssert.Error(await ws.Client.GetAsync(Url(ws, $"/nope?repo={repo}"), Ct), HttpStatusCode.NotFound, ChartErrors.Codes.ChartNotFound);
        await ApiAssert.Error(await ws.Client.GetAsync(Url(ws, $"/web?repo={repo}&version=9.9.9"), Ct), HttpStatusCode.NotFound,
            ChartErrors.Codes.VersionNotFound);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ftp://charts.example.com")]
    [InlineData("charts.example.com")]
    [InlineData("https://user:pass@charts.example.com")]
    public async Task List_InvalidRepoUrl_IsBadRequest(string repo)
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await ws.Client.GetAsync(Url(ws, $"?repo={Uri.EscapeDataString(repo)}"), Ct), HttpStatusCode.BadRequest,
            ChartErrors.Codes.RepoUrlInvalid);
    }

    [Theory]
    [InlineData(ChartRepositoryFailure.Unreachable, ChartErrors.Codes.RepoUnreachable)]
    [InlineData(ChartRepositoryFailure.NotFound, ChartErrors.Codes.RepoNotFound)]
    [InlineData(ChartRepositoryFailure.TooLarge, ChartErrors.Codes.RepoTooLarge)]
    [InlineData(ChartRepositoryFailure.Invalid, ChartErrors.Codes.RepoInvalid)]
    public async Task List_ReaderFailure_IsBadGateway_WithItsCode(ChartRepositoryFailure failure, string code)
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var repo = NewRepo();
        api.Charts.Failures[repo] = new ChartRepositoryException(failure, "charts.example.com answered HTTP 500.");

        await ApiAssert.Error(await ws.Client.GetAsync(Url(ws, $"?repo={Uri.EscapeDataString(repo)}"), Ct), HttpStatusCode.BadGateway, code);
    }

    [Fact]
    public async Task Repositories_UsedByApps_First_ThenSuggestions_UnknownWorkspace_IsNotFound()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var suggested = ChartSuggestions.All[0];
        using (var scope = api.Services.CreateScope())
        {
            var clusters = scope.ServiceProvider.GetRequiredService<IClusterRepository>();
            var cluster = Cluster.Import(ws.Id, "imported", "ciphertext", "https://10.0.0.1:6443", "default", false, "tester", Now);
            await clusters.AddAsync(cluster, Ct);
            await clusters.SaveChangesAsync(Ct);
            var apps = scope.ServiceProvider.GetRequiredService<IAppRepository>();
            foreach (var (name, url) in new[] { ("a", "https://charts.mine.example.com/"), ("b", "https://charts.mine.example.com"), ("c", suggested.Url) })
                await apps.AddAsync(new App(ws.Id, cluster.Id, name, "apps", AppSourceType.HelmRepo, url, "web", "1.0.0", null, null,
                    adoptExisting: false, overwriteSecrets: false, App.DefaultTimeoutSeconds, "tester", Now), Ct);
            await apps.SaveChangesAsync(Ct);
        }

        var response = await ApiAssert.Success<ChartRepositoriesResponse>(await ws.Client.GetAsync(Url(ws, ChartEndpoints.Repositories), Ct));

        Assert.Equal(new ChartRepositoryOption("https://charts.mine.example.com", null, false, 2), response.Repositories[0]);
        Assert.Equal(new ChartRepositoryOption(suggested.Url, suggested.Name, true, 1), response.Repositories[1]);
        Assert.Equal(ChartSuggestions.All.Count + 1, response.Repositories.Count);
        var otherWorkspace = Url(ws, "").Replace(ws.Id.ToString(), Guid.CreateVersion7().ToString(), StringComparison.Ordinal);
        await ApiAssert.Error(await ws.Client.GetAsync(otherWorkspace + ChartEndpoints.Repositories, Ct), HttpStatusCode.NotFound,
            WorkspaceErrors.Codes.NotFound);
        await ApiAssert.Error(await ws.Client.GetAsync($"{otherWorkspace}?repo={Uri.EscapeDataString(NewRepo())}", Ct), HttpStatusCode.NotFound,
            WorkspaceErrors.Codes.NotFound);
    }
}
