using TimeOps.Api.Endpoints;
using TimeOps.Contracts.Audit;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Servers;
using TimeOps.IntegrationTests.FeatureTests.CredentialTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ServerTest.ServerRequests;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.Injection;

/// <summary>
/// docs/security.md SEC-50: names, searches and sort fields from a request never change the SQL that runs. Quotes and comment
/// sequences are stored and found as plain text, LIKE wildcards in a search match only themselves, and a sort field is a
/// known column of the list, never a name passed on to the database.
/// </summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class SqlInjectionTests(ServerApiFactory api) : IClassFixture<ServerApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<PagedResponse<ServerSummaryResponse>> ServersAsync(TestWorkspace ws, string query = "") =>
        await ApiAssert.Success<PagedResponse<ServerSummaryResponse>>(
            await ws.Client.GetAsync(ws.Url(ServerEndpoints.Group) + query, Ct));

    private static async Task<string[]> SearchServersAsync(TestWorkspace ws, string search) =>
        (await ServersAsync(ws, "?pageSize=100&search=" + Uri.EscapeDataString(search))).Items.Select(s => s.Name).Order().ToArray();

    [Theory]
    [InlineData("O'Brien")]
    [InlineData("x'); DROP TABLE servers; --")]
    [InlineData("x' OR '1'='1")]
    [InlineData("x\" OR \"1\"=\"1")]
    [InlineData("a /* comment */ b")]
    [InlineData("back\\slash")]
    public async Task Create_NameWithSqlSyntax_IsStoredAndReadBackAsText(string name)
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await CreateAsync(ws, Create(NewHost("other"), name: "other"));

        await CreateAsync(ws, Create(NewHost(), name: name));

        var page = await ServersAsync(ws, "?pageSize=100");
        Assert.Equal(new[] { name, "other" }.Order(), page.Items.Select(s => s.Name).Order());
    }

    [Fact]
    public async Task List_SearchWithSqlSyntaxOrWildcards_MatchesOnlyTheLiteralText()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        foreach (var name in new[] { "plain", "o'brien", "a--b", "100%", "a_b", "back\\slash", "axb" })
            await CreateAsync(ws, Create(NewHost(), name: name));

        Assert.Empty(await SearchServersAsync(ws, "' OR '1'='1"));
        Assert.Empty(await SearchServersAsync(ws, "x' OR 1=1 --"));
        Assert.Equal(["o'brien"], await SearchServersAsync(ws, "'"));
        Assert.Equal(["a--b"], await SearchServersAsync(ws, "--"));
        Assert.Equal(["100%"], await SearchServersAsync(ws, "%"));
        Assert.Equal(["a_b"], await SearchServersAsync(ws, "_"));
        Assert.Equal(["back\\slash"], await SearchServersAsync(ws, "\\"));
        Assert.Equal(["a_b"], await SearchServersAsync(ws, "a_b")); // "_" is not "any one character": axb stays out
    }

    [Fact]
    public async Task AuditList_SearchWithWildcardsOrQuotes_MatchesOnlyTheLiteralText()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        foreach (var name in new[] { "plain", "o'brien", "100%", "a_b", "axb" })
            await CredentialRequests.CreateAsync(ws, CredentialRequests.TokenRequest(name));

        async Task<string[]> SearchAsync(string search) =>
            (await ApiAssert.Success<AuditEventPageResponse>(await ws.Client.GetAsync(
                ws.Url(AuditEndpoints.Group + "?pageSize=100&search=" + Uri.EscapeDataString(search)), Ct)))
            .Items.Select(e => e.TargetName).Order().ToArray();

        Assert.Empty(await SearchAsync("' OR '1'='1"));
        Assert.Equal(["o'brien"], await SearchAsync("'"));
        Assert.Equal(["100%"], await SearchAsync("%"));
        Assert.Equal(["a_b"], await SearchAsync("a_b"));
    }

    public static TheoryData<string> SortedLists =>
    [
        ServerEndpoints.Group, RunEndpoints.Group, AppEndpoints.Group, AppRunEndpoints.Group, DockerAppEndpoints.Group,
        DockerAppRunEndpoints.Group, BuildEndpoints.Group, DomainEndpoints.Group,
    ];

    public static TheoryData<string, string> HostileSorts()
    {
        var data = new TheoryData<string, string>();
        foreach (var list in SortedLists)
        foreach (var sort in new[] { "name; DROP TABLE servers; --", "name desc --", "name, (SELECT 1)", "1", "x" })
            data.Add(list, sort);
        return data;
    }

    /// <summary>
    /// A sort field cannot be a SQL parameter. <c>OrderByProperty</c> passes it to <c>EF.Property</c>, which looks the name up in
    /// the model and quotes the column itself: a name that is not a property fails before any SQL is built (today a 500), so
    /// nothing runs and nothing is sorted. The day someone builds ORDER BY text from it, this test turns red.
    /// </summary>
    [Theory]
    [MemberData(nameof(HostileSorts))]
    public async Task List_SqlInSortField_RunsNoSql(string list, string sortBy)
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await CreateAsync(ws, Create(NewHost(), name: "kept"));

        var response = await ws.Client.GetAsync(ws.Url(list) + "?sortBy=" + Uri.EscapeDataString(sortBy), Ct);

        Assert.False(response.IsSuccessStatusCode, $"{list}?sortBy={sortBy} answered {(int)response.StatusCode}");
        Assert.Equal(["kept"], (await ServersAsync(ws)).Items.Select(s => s.Name));
    }
}
