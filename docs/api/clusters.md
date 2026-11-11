# Clusters API

Kubernetes clusters of a workspace: a **single-node k3s cluster created from a server** (SSH tunnel), or a cluster
**imported from a kubeconfig** (Lens-style, reached directly). All routes are
workspace-scoped and need a session (`docs/api/auth.md`). Design: `docs/superpowers/specs/2026-11-10-kubernetes-deploy-design.md`,
engine and connection: `docs/kubernetes.md`. Types: `pnpm gen:api` (`ClusterResponse`, …). Enums are snake_case strings.

## Endpoints

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/clusters` | `ClusterResponse[]` by name | 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/clusters/{id}` | `ClusterResponse` | 404 `CLUSTER_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/clusters/from-server` | `CreateClusterFromServerRequest { serverId, name }` (name 1–100) → `ClusterResponse`. Then checks the cluster once and records the result (`status` `ready` or `unreachable` + `statusReason`); a failed check does **not** fail the create | 400 `VALIDATION_FAILED` / `CLUSTER_SERVER_NOT_READY` (server status is not `ready`) / `CLUSTER_SERVER_NOT_K3S` (no k3s in the server's facts), 404 `WORKSPACE_NOT_FOUND` / `SERVER_NOT_FOUND`, 409 `CLUSTER_SERVER_IN_USE` (already a node) / `CLUSTER_NAME_TAKEN` |
| POST | `/api/v1/workspaces/{ws}/clusters/{id}/test` | → `ClusterResponse` with `status: ready`, `kubeVersion`, `lastCheckedAt` | 404 `CLUSTER_NOT_FOUND`, 502 `CLUSTER_UNREACHABLE` (SSH to the node or the API through the tunnel failed) / `CLUSTER_KUBECONFIG_UNREADABLE` (`sudo -n cat /etc/rancher/k3s/k3s.yaml` failed: allow passwordless sudo for the SSH user). The failure is also recorded on the cluster |
| POST | `/api/v1/workspaces/{ws}/clusters/import` | `ImportClusterRequest { name, kubeconfig, context?, apiServer? }` → `ClusterResponse`. `kubeconfig` ≤ 32000 UTF-8 bytes (e.g. the output of `sudo cat /etc/rancher/k3s/k3s.yaml`), stored encrypted, **never returned**. `apiServer` (`https://host:port`, ≤ 500) replaces the kubeconfig's server and is **required when that is a loopback address** (k3s writes `127.0.0.1`). `context`: null = `current-context`. Checked once after saving (version + node count; a failed check is recorded, not returned) | 400 `VALIDATION_FAILED` / `CLUSTER_KUBECONFIG_INVALID` (not a kubeconfig, unknown context — the message lists the contexts —, missing cluster/user, `exec`/`auth-provider` plugins, file paths, no certificate/token) / `CLUSTER_API_SERVER_REQUIRED`, 404 `WORKSPACE_NOT_FOUND`, 409 `CLUSTER_NAME_TAKEN` |
| PUT | `/api/v1/workspaces/{ws}/clusters/{id}/kubeconfig` | `ReplaceKubeconfigRequest { kubeconfig, context?, apiServer? }` → `ClusterResponse` (checked again) | as import, + 404 `CLUSTER_NOT_FOUND`, 400 `CLUSTER_NOT_IMPORTED` (a server cluster has no stored kubeconfig) |
| DELETE | `/api/v1/workspaces/{ws}/clusters/{id}` | 204; removes it from TimeOps only (nothing on the server changes) | 404 `CLUSTER_NOT_FOUND`, 409 `CLUSTER_HAS_APPLICATIONS` |

## Bodies

- `ClusterResponse { id, name, kubeVersion, nodeCount, status, statusReason, lastCheckedAt, nodes, applicationCount, createdAt, source, apiServer, context, insecureTls }`.
  `source`: `server` | `kubeconfig`. Imported clusters: `nodes` is empty, `nodeCount` is what the API listed at the last
  check, `insecureTls` true when the kubeconfig disables TLS verification.
  `status`: `unknown` | `ready` | `unreachable`. `nodes[]`: `{ serverId, serverName, serverHost, role }`, `role` `server` |
  `agent` (v1: one `server` node).

## Connection

**Imported clusters** are reached directly at `apiServer` (or the kubeconfig's server). TLS is verified against the
kubeconfig's CA **chain only** (KubernetesClient does not check the host name when the kubeconfig carries a CA, like a
CA-pinned client), so any address of the cluster works without `--tls-san`. The API port (6443) must be reachable from TimeOps; opening it to the internet exposes the API
(protected only by the client certificate) — limit it with a firewall to TimeOps' address. A certificate that does
not verify (another cluster's CA, or a name mismatch when the kubeconfig has no CA) fails the check with a hint.

**Server clusters:**

Every check and application run connects to the cluster's first `server` node over SSH with its pinned host key and
stored credential, reads the k3s kubeconfig with `sudo -n` (`root` without sudo; kept in memory, **never stored or logged**), forwards a
random local port to the node's `127.0.0.1:6443` and talks to the API through it. The tunnel closes when the check or
run ends.
