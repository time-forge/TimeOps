using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Health;
using TimeOps.Docker;
using Xunit;
using DomainReason = TimeOps.Domains.Entities.AppHealthReason;
using DomainState = TimeOps.Domains.Entities.AppHealthState;

namespace TimeOps.IntegrationTests.FeatureTests.HealthTest;

/// <summary>Docker applications' classification (DockerAppHealth, spec phase 2).</summary>
public sealed class DockerAppHealthClassificationTests
{
    private static readonly Guid Ws = Guid.NewGuid();
    private static readonly Guid AppId = Guid.NewGuid();
    private static readonly Guid HostId = Guid.NewGuid();

    private static ContainerInfo C(string service, string state, string health = "", string status = "") =>
        new(service, $"shop-{service}-1", "img", state, health, status);

    private static (DomainState, DomainReason) Classify(bool deployed, params ContainerInfo[] containers) =>
        DockerAppHealth.FromContainers(Ws, AppId, HostId, deployed, containers) is var r ? (r.State, r.Reason) : default;

    [Fact]
    public void Containers_AreClassified()
    {
        Assert.Equal((DomainState.Healthy, DomainReason.Ok), Classify(true, C("web", "running"), C("db", "running", "healthy")));
        Assert.Equal((DomainState.Degraded, DomainReason.ContainerFailing), Classify(true, C("web", "running"), C("db", "exited")));
        Assert.Equal((DomainState.Degraded, DomainReason.ContainerFailing), Classify(true, C("web", "running", "unhealthy")));
        Assert.Equal((DomainState.Degraded, DomainReason.ContainerFailing), Classify(true, C("web", "restarting")));
        Assert.Equal((DomainState.Stopped, DomainReason.ContainersStopped), Classify(true, C("web", "exited"), C("db", "exited")));
        Assert.Equal((DomainState.Stopped, DomainReason.ContainersStopped), Classify(true));
        Assert.Equal((DomainState.Progressing, DomainReason.Progressing), Classify(true, C("web", "running", "starting")));
        Assert.Equal((DomainState.NotDeployed, DomainReason.NotDeployed), Classify(false, C("web", "running")));
    }

    [Fact]
    public void FailingContainer_IsNamedInTheMessageAndMetadata_WithTheHost()
    {
        var report = DockerAppHealth.FromContainers(Ws, AppId, HostId, true, [C("web", "running"), C("db", "exited", status: "Exited (1) 2 minutes ago")]);

        Assert.Equal("db (shop-db-1): exited, Exited (1) 2 minutes ago", report.Message);
        var metadata = AppHealthReport.ReadMetadata(report.MetadataJson)!;
        Assert.Equal((HostId, (Guid?)null), (metadata.DockerHostId!.Value, metadata.ClusterId));
        Assert.Equal(["db (shop-db-1): exited, Exited (1) 2 minutes ago"], metadata.Objects);
    }

    [Fact]
    public void Errors_UnreachableHost_CheckFailed_DeletedApp()
    {
        Assert.Equal(DomainReason.HostUnreachable, DockerAppHealth.FromError(Ws, AppId, HostId, DockerHostErrors.Unreachable("h", "ssh"))!.Reason);
        Assert.Equal(DomainReason.CheckFailed, DockerAppHealth.FromError(Ws, AppId, HostId, DockerHostErrors.NotFound(HostId))!.Reason);
        Assert.Null(DockerAppHealth.FromError(Ws, AppId, HostId, DockerAppErrors.NotFound(AppId)));
    }
}
