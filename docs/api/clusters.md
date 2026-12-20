# Clusters API

Kubernetes clusters of a workspace: a **single-node k3s cluster created from a server**, or a cluster **imported from a
kubeconfig** (as in desktop Kubernetes tools). Both are reached directly with a stored, encrypted kubeconfig. Their objects (pods,
deployments, …): `docs/api/cluster-resources.md`. All routes are
workspace-scoped and need a session (`docs/api/auth.md`). Design: `docs/superpowers/specs/2026-11-10-kubernetes-deploy-design.md`,
engine and connection: `docs/kubernetes.md`. Types: `pnpm gen:api` (`ClusterResponse`, …). Enums are snake_case strings.

## Endpoints

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/clusters` | `ClusterResponse[]` by name | 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/clusters/{id}` | `ClusterResponse` | 404 `CLUSTER_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/clusters/from-server` | `CreateClusterFromServerRequest { serverId, name }` (name 1–100) → `ClusterResponse`. Then checks the cluster once and records the result (`status` `ready` or `unreachable` + `statusReason`); a failed check does **not** fail the create | 400 `VALIDATION_FAILED` / `CLUSTER_SERVER_NOT_READY` (server status is not `ready`) / `CLUSTER_SERVER_NOT_K3S` (no k3s in the server's facts), 404 `WORKSPACE_NOT_FOUND` / `SERVER_NOT_FOUND`, 409 `CLUSTER_SERVER_IN_USE` (already a node) / `CLUSTER_NAME_TAKEN` |
| POST | `/api/v1/workspaces/{ws}/clusters/{id}/test` | → `ClusterResponse` with `status: ready`, `kubeVersion`, `lastCheckedAt` | 404 `CLUSTER_NOT_FOUND`, 502 `CLUSTER_UNREACHABLE` (the API did not answer; server clusters: also SSH to the node failed while reading a missing kubeconfig) / `CLUSTER_KUBECONFIG_UNREADABLE` (`sudo -n cat /etc/rancher/k3s/k3s.yaml` failed: allow passwordless sudo for the SSH user). The failure is also recorded on the cluster |
| POST | `/api/v1/workspaces/{ws}/clusters/{id}/refresh-credentials` | Server clusters: reads the k3s kubeconfig over SSH again, stores it and checks the cluster → `ClusterResponse`. Use after k3s was reinstalled or its certificates rotated | 404 `CLUSTER_NOT_FOUND`, 400 `CLUSTER_NOT_FROM_SERVER` (imported: replace its kubeconfig instead), 502 `CLUSTER_UNREACHABLE` / `CLUSTER_KUBECONFIG_UNREADABLE` (recorded on the cluster) |
| POST | `/api/v1/workspaces/{ws}/clusters/import` | `ImportClusterRequest { name, kubeconfig, context?, apiServer? }` → `ClusterResponse`. `kubeconfig` ≤ 32000 UTF-8 bytes (e.g. the output of `sudo cat /etc/rancher/k3s/k3s.yaml`), stored encrypted, **never returned**. `apiServer` (`https://host:port`, ≤ 500) replaces the kubeconfig's server and is **required when that is a loopback address** (k3s writes `127.0.0.1`). `context`: null = `current-context`. Checked once after saving (version + node count; a failed check is recorded, not returned) | 400 `VALIDATION_FAILED` / `CLUSTER_KUBECONFIG_INVALID` (not a kubeconfig, unknown context — the message lists the contexts —, missing cluster/user, `exec`/`auth-provider` plugins, file paths, no certificate/token) / `CLUSTER_API_SERVER_REQUIRED`, 404 `WORKSPACE_NOT_FOUND`, 409 `CLUSTER_NAME_TAKEN` |
| PUT | `/api/v1/workspaces/{ws}/clusters/{id}/kubeconfig` | `ReplaceKubeconfigRequest { kubeconfig, context?, apiServer? }` → `ClusterResponse` (checked again) | as import, + 404 `CLUSTER_NOT_FOUND`, 400 `CLUSTER_NOT_IMPORTED` (a server cluster's kubeconfig is read over SSH: use refresh-credentials) |
| DELETE | `/api/v1/workspaces/{ws}/clusters/{id}` | 204; removes it from TimeOps only (nothing on the server changes) | 404 `CLUSTER_NOT_FOUND`, 409 `CLUSTER_HAS_APPLICATIONS` / `CLUSTER_USED_BY_VARIABLE_GROUP` (a variable group's scope names it: change the scope first) |

## Bodies

- `ClusterResponse { id, name, kubeVersion, nodeCount, status, statusReason, lastCheckedAt, nodes, applicationCount, createdAt, source, apiServer, context, insecureTls }`.
  `source`: `server` | `kubeconfig`. Imported clusters: `nodes` is empty, `nodeCount` is what the API listed at the last
  check, `insecureTls` true when the kubeconfig disables TLS verification. `apiServer`: the API address used (server
  clusters: `https://<node host>:6443`, null until the kubeconfig was first read).
  `status`: `unknown` | `ready` | `unreachable`. `nodes[]`: `{ serverId, serverName, serverHost, role }`, `role` `server` |
  `agent` (v1: one `server` node).

## Connection

**Imported clusters** are reached directly at `apiServer` (or the kubeconfig's server). TLS is verified against the
kubeconfig's CA **chain only** (KubernetesClient does not check the host name when the kubeconfig carries a CA, like a
CA-pinned client), so any address of the cluster works without `--tls-san`. The API port (6443) must be reachable from TimeOps; opening it to the internet exposes the API
(protected only by the client certificate) — limit it with a firewall to TimeOps' address. A certificate that does
not verify (another cluster's CA, or a name mismatch when the kubeconfig has no CA) fails the check with a hint.

**Server clusters** are reached the same way, directly at `https://<node host>:6443` (IPv6 in brackets). TimeOps
reads the k3s kubeconfig over SSH (pinned host key, stored credential, `sudo -n`; `root` without sudo) **once**: when
the cluster is created, on `refresh-credentials`, and the first time a cluster created before this change is opened
(backfill). Editing the node's host moves `apiServer` with it on the next connection. It is stored like an imported one (`ISecretProtector`, purpose `kubeconfig`), **never returned or logged**.
The k3s certificate does not list the node's public address, but the kubeconfig carries the cluster CA, so TLS passes
without `--tls-san`. The k3s profile opens 6443 in ufw; TimeOps must be able to reach it. When it cannot (or k3s was
reinstalled), the check fails with a hint naming port 6443 and Refresh credentials. The SSH tunnel used before is kept
in the code (`SshTunnelClusterConnector.OpenAsync`) for later reuse, not called.

**Text fields** (SEC-54): `name` (create from a server, import) hold no control, invisible or text-direction character (`U+202E`, zero-width,
NUL; line breaks and tabs only in descriptions); else 400 `VALIDATION_FAILED` with the field.
