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

    private static string B64(string text) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text));

    [Fact]
    public void Prepare_StoreValue_ReplacesLiveValue_EvenWithoutOverwrite()
    {
        var (body, kept) = SecretPreserver.Prepare(J($$$"""{"kind":"Secret","stringData":{"password":"newpass"}}"""),
            J($$$"""{"kind":"Secret","data":{"password":"{{{B64("oldpass")}}}"}}"""), false, ["newpass"]);

        Assert.Equal(B64("newpass"), (string?)body["data"]!["password"]);
        Assert.Empty(kept);
    }

    [Fact]
    public void Prepare_ChartRandomValue_StillKept_NextToStoreValue()
    {
        var (body, kept) = SecretPreserver.Prepare(
            J($$$"""{"kind":"Secret","data":{"password":"{{{B64("newpass")}}}","random":"{{{B64("r4nd0m-new")}}}"}}"""),
            J($$$"""{"kind":"Secret","data":{"password":"{{{B64("oldpass")}}}","random":"{{{B64("r4nd0m-old")}}}"}}"""), false, ["newpass"]);

        Assert.Equal(B64("newpass"), (string?)body["data"]!["password"]);
        Assert.Equal(B64("r4nd0m-old"), (string?)body["data"]!["random"]);
        Assert.Equal(["random"], kept);
    }

    [Fact]
    public void Prepare_StoreValueEmbeddedInKey_Replaces()
    {
        var (body, _) = SecretPreserver.Prepare(J("""{"kind":"Secret","stringData":{"url":"postgres://a:newpass@db/app"}}"""),
            J($$$"""{"kind":"Secret","data":{"url":"{{{B64("postgres://a:oldpass@db/app")}}}"}}"""), false, ["newpass"]);

        Assert.Equal(B64("postgres://a:newpass@db/app"), (string?)body["data"]!["url"]);
    }

    [Fact]
    public void Prepare_ShortStoreValue_WholeValue_Replaces()
    {
        var (body, kept) = SecretPreserver.Prepare(J($$$"""{"kind":"Secret","data":{"pin":"{{{B64("abc")}}}"}}"""),
            J($$$"""{"kind":"Secret","data":{"pin":"{{{B64("xyz")}}}"}}"""), false, ["abc"]);

        Assert.Equal(B64("abc"), (string?)body["data"]!["pin"]);
        Assert.Empty(kept);
    }

    [Fact]
    public void Prepare_ShortStoreValue_InsideAnotherValue_StillKept()
    {
        var (body, kept) = SecretPreserver.Prepare(J($$$"""{"kind":"Secret","data":{"random":"{{{B64("xabcx-new")}}}"}}"""),
            J($$$"""{"kind":"Secret","data":{"random":"{{{B64("r4nd0m-old")}}}"}}"""), false, ["abc"]);

        Assert.Equal(B64("r4nd0m-old"), (string?)body["data"]!["random"]);
        Assert.Equal(["random"], kept);
    }
}
