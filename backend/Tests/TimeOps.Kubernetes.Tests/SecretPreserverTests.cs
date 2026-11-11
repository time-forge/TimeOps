using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Apply;
using Xunit;

namespace TimeOps.Kubernetes.Tests;

public sealed class SecretPreserverTests
{
    private static JsonObject J(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void Prepare_StringData_BecomesBase64Data()
    {
        var (body, kept) = SecretPreserver.Prepare(J("""{"kind":"Secret","stringData":{"user":"admin"},"data":{"x":"eA=="}}"""), null, false);

        Assert.Null(body["stringData"]);
        Assert.Equal("YWRtaW4=", (string?)body["data"]!["user"]);
        Assert.Equal("eA==", (string?)body["data"]!["x"]);
        Assert.Empty(kept);
    }

    [Fact]
    public void Prepare_ExistingKeys_KeepClusterValue_NewKeysAdded()
    {
        var (body, kept) = SecretPreserver.Prepare(J("""{"kind":"Secret","data":{"password":"bmV3","token":"dA=="}}"""),
            J("""{"kind":"Secret","data":{"password":"b2xk"}}"""), false);

        Assert.Equal("b2xk", (string?)body["data"]!["password"]);
        Assert.Equal("dA==", (string?)body["data"]!["token"]);
        Assert.Equal(["password"], kept);
    }

    [Fact]
    public void Prepare_Overwrite_UsesRendered()
    {
        var (body, kept) = SecretPreserver.Prepare(J("""{"kind":"Secret","data":{"password":"bmV3"}}"""),
            J("""{"kind":"Secret","data":{"password":"b2xk"}}"""), true);

        Assert.Equal("bmV3", (string?)body["data"]!["password"]);
        Assert.Empty(kept);
    }
}
