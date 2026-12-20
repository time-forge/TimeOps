using TimeOps.Application.Features.Docker;
using TimeOps.Docker;
using TimeOps.Domains.Entities;
using Xunit;

namespace TimeOps.UnitTests.Features.Docker;

/// <summary>
/// The stored container snapshot (spec 2026-12-20-docker-app-resource-view-design, decisions 1–5): details from inspect,
/// shed before any container when the JSON is too long for its column.
/// </summary>
public sealed class DockerMappingsContainersTests
{
    private static readonly DateTime Started = new(2026, 12, 18, 6, 30, 0, DateTimeKind.Utc);

    private static ContainerInfo Container(string name, string service = "web") =>
        new(service, name, "nginx:alpine", "running", "healthy", "Up 2 days (healthy)")
        {
            Ports = [new PortInfo("0.0.0.0", 8080, 80, "tcp")],
            Networks = ["shop_default"],
        };

    private static ContainerDetails Details(string name, int restarts = 3, int mounts = 1, int mountLength = 10) =>
        new("c0ffee" + name, name, "nginx:alpine", "sha256:" + new string('a', 64), "running", null, restarts, Started, Started, null,
            "unless-stopped", 0, "healthy", 0, null, null, [],
            [.. Enumerable.Range(0, mounts).Select(i => new ContainerMount(ContainerMount.VolumeType, $"shop_data{i}", "/var/lib/docker/volumes/x",
                "/data/" + new string('d', mountLength) + i, false))],
            [], new Dictionary<string, string>());

    [Fact]
    public void WriteContainers_WithDetails_StoresThem()
    {
        var json = DockerMappings.WriteContainers([Container("shop-web-1")], new Dictionary<string, ContainerDetails> { ["shop-web-1"] = Details("shop-web-1") });

        var c = Assert.Single(DockerMappings.ReadContainers(json));
        Assert.Equal("c0ffeeshop-web-1", c.Id);
        Assert.Equal("sha256:" + new string('a', 64), c.ImageId);
        Assert.Equal(3, c.RestartCount);
        Assert.Null(c.ExitCode);
        Assert.Equal(Started, c.StartedAt);
        Assert.Equal("shop_data0", Assert.Single(c.Mounts!).Name);
        Assert.Equal(["shop_default"], c.Networks);
    }

    [Fact]
    public void WriteContainers_WithoutDetailsForOne_KeepsItPlain()
    {
        var json = DockerMappings.WriteContainers([Container("shop-web-1"), Container("shop-db-1", "db")],
            new Dictionary<string, ContainerDetails> { ["shop-web-1"] = Details("shop-web-1") });

        var containers = DockerMappings.ReadContainers(json);
        Assert.Equal(2, containers.Count);
        Assert.Null(containers[1].RestartCount);
        Assert.Null(containers[1].Mounts);
    }

    [Fact]
    public void WriteContainers_TooLong_DropsDetailsBeforeContainers()
    {
        var containers = Enumerable.Range(0, 60).Select(i => Container($"shop-web-{i}")).ToList();
        var details = containers.ToDictionary(c => c.Name, c => Details(c.Name, mounts: 4, mountLength: 60));

        var json = DockerMappings.WriteContainers(containers, details);

        Assert.True(json.Length <= DockerApp.ContainersJsonMaxLength);
        var read = DockerMappings.ReadContainers(json);
        Assert.Equal(60, read.Count);
        Assert.All(read, c =>
        {
            Assert.Null(c.Mounts);
            Assert.Null(c.Id);
            Assert.Null(c.RestartCount);
            Assert.Single(c.Ports);
            Assert.Equal(["shop_default"], c.Networks);
        });
    }

    [Fact]
    public void WriteContainers_TooLongEvenWithoutDetails_DropsContainersFromTheEnd()
    {
        var containers = Enumerable.Range(0, 400).Select(i => Container($"shop-web-{i}")).ToList();
        var details = containers.ToDictionary(c => c.Name, c => Details(c.Name));

        var json = DockerMappings.WriteContainers(containers, details);

        Assert.True(json.Length <= DockerApp.ContainersJsonMaxLength);
        var read = DockerMappings.ReadContainers(json);
        Assert.InRange(read.Count, 1, 399);
        Assert.Equal("shop-web-0", read[0].Name);
        Assert.All(read, c => Assert.Null(c.Mounts));
    }

    [Fact]
    public void ReadContainers_OldRecord_HasNullDetails()
    {
        const string stored = """
            [{"service":"web","name":"shop-web-1","image":"nginx:alpine","state":"running","health":"","status":"Up 2 days",
              "ports":[{"hostIp":"","hostPort":null,"containerPort":80,"protocol":"tcp"}],"networks":["shop_default"]}]
            """;

        var c = Assert.Single(DockerMappings.ReadContainers(stored));

        Assert.Null(c.Id);
        Assert.Null(c.ImageId);
        Assert.Null(c.RestartCount);
        Assert.Null(c.StartedAt);
        Assert.Null(c.Mounts);
        Assert.Equal(80, Assert.Single(c.Ports).ContainerPort);
    }
}
