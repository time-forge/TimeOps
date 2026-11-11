using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Apply;
using Xunit;

namespace TimeOps.Kubernetes.Tests;

public sealed class ObjectDiffTests
{
    private static JsonObject J(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void Changes_IgnoresServerSetMetadataStatusAndRevision()
    {
        var live = J("""{"metadata":{"name":"a","uid":"1","resourceVersion":"5","generation":2,"creationTimestamp":"x","managedFields":[1],"annotations":{"timeops.io/revision":"1"}},"status":{"ready":1},"data":{"k":"v"}}""");
        var desired = J("""{"metadata":{"name":"a","uid":"1","resourceVersion":"6","generation":3,"managedFields":[2],"annotations":{"timeops.io/revision":"2"}},"data":{"k":"v"}}""");

        Assert.Empty(ObjectDiff.Changes(live, desired));
    }

    [Fact]
    public void Changes_NestedArrayValue_ListsPath()
    {
        var live = J("""{"spec":{"template":{"spec":{"containers":[{"name":"web","image":"nginx:1"}]}}}}""");
        var desired = J("""{"spec":{"template":{"spec":{"containers":[{"name":"web","image":"nginx:2"}]}}}}""");

        Assert.Equal(["spec.template.spec.containers[0].image"], ObjectDiff.Changes(live, desired));
    }

    [Fact]
    public void Changes_AddedRemovedKeysAndArrayLength_AreListed()
    {
        var live = J("""{"data":{"a":"1","b":"2"},"list":[1]}""");
        var desired = J("""{"data":{"a":"1","c":"3"},"list":[1,2]}""");

        Assert.Equal(["data.b", "data.c", "list[1]"], ObjectDiff.Changes(live, desired));
    }
}
