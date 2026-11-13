# Monitoring API

Step 1 of the monitoring plan (`docs/roadmap.md` "Monitoring plan"): one picture of now, assembled live from what
TimeOps already reads. Nothing is stored besides the servers' samples. Needs a session (`docs/api/auth.md`).

| Method | Route | Success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/monitoring/overview` | `MonitoringOverviewResponse { generatedAt, servers, clusters, applications, issues }` | 404 `WORKSPACE_NOT_FOUND` |

## Sources

| Part | Read from |
|---|---|
| `servers` | Each server's latest sample and its samples within `Monitoring:RetentionMinutes` (the SSH monitoring worker, `server_metric_samples`) |
| `clusters` | The Kubernetes API of each cluster: nodes, pods (all namespaces, capped) and `metrics.k8s.io` usage (metrics-server, bundled with k3s). Clusters are read one after another, **10 seconds each at most**: a cluster that does not answer is returned with `reachable: false` and an `error`, it never fails the call |
| `applications` | The pods labelled `timeops.io/app` with the application's id, in its cluster |

## Bodies

- `MonitoringServerResponse { id, name, host, status, statusReason, cpuPercent, memoryPercent, diskPercent,
  sampledAt, history [{ at, cpuPercent, memoryPercent, diskPercent }] }`: percentages null before the first sample.
- `MonitoringClusterResponse { id, name, reachable, error, metricsAvailable, nodesReady, nodesTotal,
  cpuCapacityMillicores, cpuUsageMillicores, memoryCapacityBytes, memoryUsageBytes, podsTotal, podsProgressing,
  podsFailing, truncated }`: usage null when metrics-server does not answer; `truncated` = the pod list hit its cap.
- `MonitoringApplicationResponse { id, name, namespace, clusterId, clusterName, environment, health, podsReady,
  podsTotal, restarts, cpuUsageMillicores, memoryUsageBytes }`. `health`:
  - `healthy`: every pod running and ready, or completed;
  - `progressing`: starting, pending, not ready yet;
  - `degraded`: a pod is failing (CrashLoopBackOff, ImagePullBackOff, Error, OOMKilled…);
  - `not_deployed`: never applied;
  - `no_pods`: applied, runs no pods;
  - `unknown`: its cluster could not be read.
- `MonitoringIssueResponse { severity: critical | warning, kind: server | cluster | node | pod | application, title,
  detail, serverId, clusterId, appId, namespace, name }`, most severe first:

| Issue | Severity |
|---|---|
| Server unreachable | critical |
| Server warning (its status reason) | warning |
| Server disk or memory ≥ 90 % | warning |
| Cluster cannot be read | critical |
| Node not ready | critical |
| Pod failing | critical |
| Pod restarted ≥ 5 times (while running) | warning |
| Application degraded | critical |

The page refreshes every 30 seconds. Every call reads every cluster, so the Api does not poll this by itself.
