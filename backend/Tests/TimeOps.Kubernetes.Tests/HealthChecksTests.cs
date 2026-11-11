using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Health;
using Xunit;

namespace TimeOps.Kubernetes.Tests;

public sealed class HealthChecksTests
{
    private static JsonObject J(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void Deployment_AllAvailable_Healthy() =>
        Assert.Equal(Health.Health.Healthy, HealthChecks.Evaluate(J("""
            {"apiVersion":"apps/v1","kind":"Deployment","metadata":{"generation":2},"spec":{"replicas":3},
             "status":{"observedGeneration":2,"updatedReplicas":3,"availableReplicas":3,"readyReplicas":3}}
            """)).Health);

    [Fact]
    public void Deployment_OldGeneration_Progressing()
    {
        var (health, detail) = HealthChecks.Evaluate(J("""
            {"apiVersion":"apps/v1","kind":"Deployment","metadata":{"generation":3},"spec":{"replicas":3},
             "status":{"observedGeneration":2,"updatedReplicas":3,"availableReplicas":1}}
            """));

        Assert.Equal(Health.Health.Progressing, health);
        Assert.Equal("1/3 ready", detail);
    }

    [Fact]
    public void Deployment_ProgressDeadlineExceeded_Degraded() =>
        Assert.Equal(Health.Health.Degraded, HealthChecks.Evaluate(J("""
            {"apiVersion":"apps/v1","kind":"Deployment","spec":{"replicas":1},
             "status":{"conditions":[{"type":"Progressing","status":"False","reason":"ProgressDeadlineExceeded"}]}}
            """)).Health);

    [Fact]
    public void StatefulSet_RevisionMismatch_Progressing() =>
        Assert.Equal(Health.Health.Progressing, HealthChecks.Evaluate(J("""
            {"apiVersion":"apps/v1","kind":"StatefulSet","spec":{"replicas":2},
             "status":{"readyReplicas":2,"currentRevision":"a","updateRevision":"b"}}
            """)).Health);

    [Fact]
    public void DaemonSet_Ready_Healthy() =>
        Assert.Equal(Health.Health.Healthy, HealthChecks.Evaluate(J("""
            {"apiVersion":"apps/v1","kind":"DaemonSet","status":{"desiredNumberScheduled":2,"numberReady":2}}
            """)).Health);

    [Fact]
    public void Job_Failed_Degraded() =>
        Assert.Equal(Health.Health.Degraded, HealthChecks.Evaluate(J("""
            {"apiVersion":"batch/v1","kind":"Job","status":{"failed":1,"conditions":[{"type":"Failed","status":"True"}]}}
            """)).Health);

    [Fact]
    public void Job_Succeeded_Healthy() =>
        Assert.Equal(Health.Health.Healthy, HealthChecks.Evaluate(J("""{"apiVersion":"batch/v1","kind":"Job","status":{"succeeded":1}}""")).Health);

    [Fact]
    public void Pvc_Bound_Healthy() =>
        Assert.Equal(Health.Health.Healthy, HealthChecks.Evaluate(J("""{"apiVersion":"v1","kind":"PersistentVolumeClaim","status":{"phase":"Bound"}}""")).Health);

    [Fact]
    public void Crd_NotEstablished_Progressing() =>
        Assert.Equal(Health.Health.Progressing, HealthChecks.Evaluate(J("""{"apiVersion":"apiextensions.k8s.io/v1","kind":"CustomResourceDefinition"}""")).Health);

    [Fact]
    public void ConfigMap_Healthy() =>
        Assert.Equal(Health.Health.Healthy, HealthChecks.Evaluate(J("""{"apiVersion":"v1","kind":"ConfigMap"}""")).Health);
}
