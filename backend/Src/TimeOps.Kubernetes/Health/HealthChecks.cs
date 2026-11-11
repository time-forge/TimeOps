using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Manifests;

namespace TimeOps.Kubernetes.Health;

public enum Health
{
    Healthy,
    Progressing,
    Degraded,
}

/// <summary>Health per kind (spec "Health"); kinds without a rule are healthy once applied.</summary>
public static class HealthChecks
{
    private const string Apps = "apps";
    private const string Batch = "batch";
    private const string Deployment = "Deployment";
    private const string StatefulSet = "StatefulSet";
    private const string DaemonSet = "DaemonSet";
    private const string Job = "Job";
    private const string Pvc = "PersistentVolumeClaim";
    private const string Bound = "Bound";
    private const string True = "True";
    private const string ProgressDeadlineExceeded = "ProgressDeadlineExceeded";

    public static bool HasCheck(string group, string kind) => (group, kind) switch
    {
        (Apps, Deployment or StatefulSet or DaemonSet) or (Batch, Job) or (KnownKinds.CoreGroup, Pvc) => true,
        _ => KnownKinds.IsCrd(group, kind),
    };

    public static (Health Health, string Detail) Evaluate(JsonObject live)
    {
        var apiVersion = (string?)live["apiVersion"] ?? "";
        var group = apiVersion.Contains('/') ? apiVersion[..apiVersion.IndexOf('/')] : KnownKinds.CoreGroup;
        var kind = (string?)live["kind"] ?? "";
        var status = live["status"] as JsonObject ?? [];
        return (group, kind) switch
        {
            (Apps, Deployment) => DeploymentHealth(live, status),
            (Apps, StatefulSet) => StatefulSetHealth(live, status),
            (Apps, DaemonSet) => DaemonSetHealth(live, status),
            (Batch, Job) => JobHealth(status),
            (KnownKinds.CoreGroup, Pvc) => (string?)status["phase"] == Bound
                ? (Health.Healthy, Bound.ToLowerInvariant())
                : (Health.Progressing, $"phase {(string?)status["phase"] ?? "Pending"}"),
            _ when KnownKinds.IsCrd(group, kind) => Condition(status, "Established") == True
                ? (Health.Healthy, "established")
                : (Health.Progressing, "not established yet"),
            _ => (Health.Healthy, ""),
        };
    }

    private static (Health, string) DeploymentHealth(JsonObject live, JsonObject status)
    {
        var desired = Int(live["spec"]?["replicas"], 1);
        var available = Int(status["availableReplicas"]);
        var detail = $"{available}/{desired} ready";
        if (status["conditions"] is JsonArray conditions && conditions.Any(c =>
                (string?)c?["type"] == "Progressing" && (string?)c?["reason"] == ProgressDeadlineExceeded))
            return (Health.Degraded, $"{detail}, progress deadline exceeded");
        var current = Int(status["observedGeneration"]) >= Int(live["metadata"]?["generation"]);
        return current && Int(status["updatedReplicas"]) == desired && available == desired
            ? (Health.Healthy, detail)
            : (Health.Progressing, detail);
    }

    private static (Health, string) StatefulSetHealth(JsonObject live, JsonObject status)
    {
        var desired = Int(live["spec"]?["replicas"], 1);
        var ready = Int(status["readyReplicas"]);
        var detail = $"{ready}/{desired} ready";
        var current = Int(status["observedGeneration"]) >= Int(live["metadata"]?["generation"]);
        var revision = (string?)status["updateRevision"] is not { } update || (string?)status["currentRevision"] == update;
        return current && ready == desired && revision ? (Health.Healthy, detail) : (Health.Progressing, detail);
    }

    private static (Health, string) DaemonSetHealth(JsonObject live, JsonObject status)
    {
        var desired = Int(status["desiredNumberScheduled"]);
        var ready = Int(status["numberReady"]);
        var current = Int(status["observedGeneration"]) >= Int(live["metadata"]?["generation"]);
        var detail = $"{ready}/{desired} ready";
        return current && ready == desired && status.ContainsKey("desiredNumberScheduled") ? (Health.Healthy, detail) : (Health.Progressing, detail);
    }

    private static (Health, string) JobHealth(JsonObject status)
    {
        if (Int(status["succeeded"]) >= 1) return (Health.Healthy, "succeeded");
        if (Condition(status, "Failed") == True) return (Health.Degraded, "failed");
        return (Health.Progressing, "running");
    }

    private static string? Condition(JsonObject status, string type) =>
        status["conditions"] is JsonArray conditions
            ? (string?)conditions.FirstOrDefault(c => (string?)c?["type"] == type)?["status"]
            : null;

    private static long Int(JsonNode? node, long fallback = 0) => node is JsonValue value && value.TryGetValue<long>(out var n) ? n : fallback;
}
