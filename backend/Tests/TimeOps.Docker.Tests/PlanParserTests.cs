using Xunit;

namespace TimeOps.Docker.Tests;

/// <summary>`compose up --dry-run` output as Compose 2.32 prints it (captured on a real daemon).</summary>
public sealed class PlanParserTests
{
    private const string Project = "timeops-dry";

    [Fact]
    public void ParsePlan_NewProject_CreatesNetworkAndContainers()
    {
        string[] lines =
        [
            " DRY-RUN MODE -  Network timeops-dry_default  Creating",
            " DRY-RUN MODE -  Network timeops-dry_default  Created",
            " DRY-RUN MODE -  Container timeops-dry-cache-1  Creating",
            " DRY-RUN MODE -  Container timeops-dry-web-1  Creating",
            " DRY-RUN MODE -  Container timeops-dry-web-1  Created",
            " DRY-RUN MODE -  Container timeops-dry-cache-1  Created",
            " DRY-RUN MODE -  Container timeops-dry-cache-1  Starting",
            " DRY-RUN MODE -  Container timeops-dry-web-1  Starting",
            " DRY-RUN MODE -  Container timeops-dry-web-1  Started",
            " DRY-RUN MODE -  Container timeops-dry-cache-1  Started",
        ];

        var plan = DockerClient.ParsePlan(lines, Project);

        Assert.Equal(
        [
            new PlannedChange(PlannedKind.Network, "timeops-dry_default", null, PlannedAction.Create),
            new PlannedChange(PlannedKind.Container, "timeops-dry-cache-1", "cache", PlannedAction.Create),
            new PlannedChange(PlannedKind.Container, "timeops-dry-web-1", "web", PlannedAction.Create),
        ], plan);
    }

    [Fact]
    public void ParsePlan_RunningProject_ReportsRecreateRemovePullAndCreate()
    {
        string[] lines =
        [
            " DRY-RUN MODE -  api Pulling ",
            " DRY-RUN MODE -  api Pulled ",
            " DRY-RUN MODE -  Container timeops-dry-cache-1  Stopping",
            " DRY-RUN MODE -  Container timeops-dry-cache-1  Stopped",
            " DRY-RUN MODE -  Container timeops-dry-cache-1  Removing",
            " DRY-RUN MODE -  Container timeops-dry-cache-1  Removed",
            " DRY-RUN MODE -  Container timeops-dry-api-1  Creating",
            " DRY-RUN MODE -  Container timeops-dry-web-1  Recreate",
            " DRY-RUN MODE -  Container timeops-dry-web-1  Recreated",
            " DRY-RUN MODE -  Container timeops-dry-api-1  Created",
            " DRY-RUN MODE -  Container ebaa43237bd9_timeops-dry-web-1  Starting",
            " DRY-RUN MODE -  Container ebaa43237bd9_timeops-dry-web-1  Started",
            " DRY-RUN MODE -  Container timeops-dry-api-1  Starting",
            " DRY-RUN MODE -  Container timeops-dry-api-1  Started",
        ];

        var plan = DockerClient.ParsePlan(lines, Project);

        Assert.Equal(
        [
            new PlannedChange(PlannedKind.Image, "api", null, PlannedAction.Pull),
            new PlannedChange(PlannedKind.Container, "timeops-dry-cache-1", "cache", PlannedAction.Remove),
            new PlannedChange(PlannedKind.Container, "timeops-dry-api-1", "api", PlannedAction.Create),
            new PlannedChange(PlannedKind.Container, "timeops-dry-web-1", "web", PlannedAction.Recreate),
        ], plan);
    }

    [Fact]
    public void ParsePlan_UnchangedProject_AndNoise()
    {
        string[] lines =
        [
            " DRY-RUN MODE -  Container timeops-dry-web-1  Running",
            "some unrelated warning",
            " DRY-RUN MODE -  Container custom-name  Running",
        ];

        var plan = DockerClient.ParsePlan(lines, Project);

        Assert.Equal(
        [
            new PlannedChange(PlannedKind.Container, "timeops-dry-web-1", "web", PlannedAction.Unchanged),
            new PlannedChange(PlannedKind.Container, "custom-name", null, PlannedAction.Unchanged),
        ], plan);
    }

    /// <summary>Verbs this version does not know, and names that only look like <c>project-service-n</c>.</summary>
    [Fact]
    public void ParsePlan_UnknownVerbs_AreIgnored_UnusualNamesHaveNoService()
    {
        string[] lines =
        [
            " DRY-RUN MODE -  web Interrupted",
            " DRY-RUN MODE -  Container timeops-dry-web-1  Waiting",
            " DRY-RUN MODE -  Container timeops-dry-job  Creating",
            " DRY-RUN MODE -  Container timeops-dry-web-blue  Creating",
        ];

        var plan = DockerClient.ParsePlan(lines, Project);

        Assert.Equal(
        [
            new PlannedChange(PlannedKind.Container, "timeops-dry-job", null, PlannedAction.Create),
            new PlannedChange(PlannedKind.Container, "timeops-dry-web-blue", null, PlannedAction.Create),
        ], plan);
    }
}
