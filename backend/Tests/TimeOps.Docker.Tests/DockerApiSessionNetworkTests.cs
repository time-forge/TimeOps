using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace TimeOps.Docker.Tests;

/// <summary>
/// The shared network through the Docker API (spec 2026-12-08-docker-shared-network-design): ensure checks first and creates
/// only a missing network; connect with aliases.
/// </summary>
public sealed class DockerApiSessionNetworkTests : IDisposable
{
    private readonly LocalDockerHost _host = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Answer(int status, string body = "") =>
        $"HTTP/1.1 {status} X\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}";

    private (DockerApiSession Session, ScriptedStream Stream) Session(params string[] answers)
    {
        var stream = new ScriptedStream(answers);
        return (new DockerApiSession(new DockerClient(_host, TimeSpan.FromSeconds(30)), new DockerApiConnection(stream)), stream);
    }

    /// <summary>Requests written (a JSON body has no line end, so the next request line follows it directly).</summary>
    private static int Requests(ScriptedStream stream) => Regex.Matches(stream.Written, $"(GET|POST) {DockerApiConnection.ApiPrefix}/").Count;

    [Fact]
    public async Task EnsureNetwork_Exists_DoesNothingElse()
    {
        var (session, stream) = Session(Answer(200, """{"Id":"n1","Name":"timeops-network"}"""));

        var ensured = await session.EnsureNetworkAsync(DockerNetworks.Shared, Ct);

        Assert.False(ensured.Created);
        Assert.Equal(1, Requests(stream));
        Assert.Contains($"GET /v1.41/networks/{DockerNetworks.Shared} ", stream.Written, StringComparison.Ordinal);
        Assert.DoesNotContain("/networks/create", stream.Written, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EnsureNetwork_Missing_CreatesItOnce_WithTheNameDriverAndLabel()
    {
        var (session, stream) = Session(Answer(404, """{"message":"network timeops-network not found"}"""), Answer(201, """{"Id":"n1"}"""));

        var ensured = await session.EnsureNetworkAsync(DockerNetworks.Shared, Ct);

        Assert.True(ensured.Created);
        Assert.Equal(2, Requests(stream));
        Assert.Contains("POST /v1.41/networks/create ", stream.Written, StringComparison.Ordinal);
        Assert.Contains($"\"Name\":\"{DockerNetworks.Shared}\"", stream.Written, StringComparison.Ordinal);
        Assert.Contains($"\"Driver\":\"{DockerNetworks.Driver}\"", stream.Written, StringComparison.Ordinal);
        Assert.Contains($"\"Labels\":{{\"{DockerNetworks.OwnerLabel}\":\"{DockerNetworks.OwnerValue}\"}}", stream.Written, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EnsureNetwork_CreatedMeanwhile_IsNotAnError()
    {
        var (session, _) = Session(Answer(404, "{}"), Answer(409, """{"message":"network with name timeops-network already exists"}"""));

        var ensured = await session.EnsureNetworkAsync(DockerNetworks.Shared, Ct);

        Assert.False(ensured.Created);
    }

    [Fact]
    public async Task EnsureNetwork_DaemonFails_Throws()
    {
        var (session, _) = Session(Answer(500, """{"message":"permission denied"}"""));

        await Assert.ThrowsAsync<DockerCommandException>(() => session.EnsureNetworkAsync(DockerNetworks.Shared, Ct));
    }

    [Fact]
    public async Task EnsureNetwork_NoAddressPoolLeft_ThrowsTheAddressPoolFailure()
    {
        var (session, _) = Session(Answer(404, "{}"), Answer(400, """{"message":"all predefined address pools have been fully subnetted"}"""));

        var error = await Assert.ThrowsAsync<DockerCommandException>(() => session.EnsureNetworkAsync(DockerNetworks.Shared, Ct));

        Assert.Equal(DockerFailure.AddressPoolsExhausted, error.Failure);
    }

    [Fact]
    public async Task ConnectNetwork_WithAlias_SendsTheEndpointAliases()
    {
        var (session, stream) = Session(Answer(200));

        await session.ConnectNetworkAsync(DockerNetworks.Shared, "pg-db-1", Ct, ["pg"]);

        Assert.Contains($"POST /v1.41/networks/{DockerNetworks.Shared}/connect ", stream.Written, StringComparison.Ordinal);
        Assert.Contains("""{"Container":"pg-db-1","EndpointConfig":{"Aliases":["pg"]}}""", stream.Written, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConnectNetwork_WithoutAlias_SendsOnlyTheContainer()
    {
        var (session, stream) = Session(Answer(200));

        await session.ConnectNetworkAsync("shop_default", "timeops-proxy-traefik-1", Ct);

        Assert.Contains("""{"Container":"timeops-proxy-traefik-1"}""", stream.Written, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConnectNetwork_AttachedWithTheAlias_DoesNothingElse()
    {
        var (session, stream) = Session(
            Answer(403, """{"message":"endpoint with name pg-db-1 already exists in network timeops-network"}"""),
            Answer(200, """{"Id":"c1","NetworkSettings":{"Networks":{"timeops-network":{"Aliases":["pg","pg-db-1"]}}}}"""));

        await session.ConnectNetworkAsync(DockerNetworks.Shared, "pg-db-1", Ct, ["pg"]);

        Assert.Equal(2, Requests(stream));
        Assert.DoesNotContain("/disconnect", stream.Written, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConnectNetwork_AttachedWithoutTheAlias_ReconnectsWithIt()
    {
        var (session, stream) = Session(
            Answer(403, """{"message":"endpoint with name pg-db-1 already exists in network timeops-network"}"""),
            Answer(200, """{"Id":"c1","NetworkSettings":{"Networks":{"timeops-network":{"Aliases":["pg-db-1"]}}}}"""),
            Answer(200),
            Answer(200));

        await session.ConnectNetworkAsync(DockerNetworks.Shared, "pg-db-1", Ct, ["pg"]);

        Assert.Equal(4, Requests(stream));
        var disconnect = stream.Written.IndexOf("/disconnect", StringComparison.Ordinal);
        Assert.True(disconnect > 0);
        Assert.Contains("\"Aliases\":[\"pg\"]", stream.Written[disconnect..], StringComparison.Ordinal);
    }

    public void Dispose() => _host.Dispose();
}
