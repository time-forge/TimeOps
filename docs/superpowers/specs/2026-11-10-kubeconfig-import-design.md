# Import a cluster from a kubeconfig

Date: 2026-11-10. Status: **draft, waiting for the user's review**. Builds on
`2026-11-10-kubernetes-deploy-design.md` (clusters, applications, runs).

## Why

Today a cluster can only be created **from a server**: TimeOps connects over SSH, runs `sudo -n cat
/etc/rancher/k3s/k3s.yaml` and tunnels to the API. This fails when the SSH user has no passwordless sudo, and it only
works for k3s servers that TimeOps manages. Desktop Kubernetes tools have a simpler path: the user runs
`sudo cat /etc/rancher/k3s/k3s.yaml` on the server and pastes the result. TimeOps gets the same option.

## Decisions (user)

| Topic | Decision |
|---|---|
| Connection | **Direct** to the API server (option A). The user gives the API address when the kubeconfig says `127.0.0.1` / `localhost` (always the case for `k3s.yaml`). No SSH tunnel for imported clusters (may come later) |
| Storage | The kubeconfig is **stored encrypted** (`ISecretProtector`, purpose `kubeconfig`). It holds a cluster-admin client certificate: never returned by the Api, never logged, never shown. It can be replaced |
| Contexts | `current-context` by default; an optional context name picks another one |

## Builder's calls (to check)

- **Cluster model**: `clusters.source` = `server` (existing) | `kubeconfig`. An imported cluster has **no nodes** in
  `cluster_nodes`; `node_count` comes from the API (list nodes) on each successful check.
- **API address override**: `apiServer` (`https://host:port`). Required when the chosen context's server is a
  loopback address (127.0.0.1, ::1, localhost); optional otherwise (it replaces the kubeconfig's server). Stored in
  `clusters.api_server` (500) and shown, because it is not secret.
- **TLS**: always verified against the kubeconfig's CA. (Review finding: KubernetesClient checks the CA chain only,
  not the host name, when the kubeconfig carries a CA; a failed verification gets a hint naming both causes, wrong CA
  or `--tls-san`.) `insecure-skip-tls-verify`
  in the kubeconfig is accepted as written (the user's choice), and the UI shows a warning badge.
- **Auth supported**: client certificate and bearer token. `exec` and `auth-provider` (EKS, GKE, OIDC plugins) are
  refused at import with a clear message (they would run programs on the TimeOps host).
- **Size**: kubeconfig ≤ 32000 characters (ciphertext column 64000).
- **Validation at import**: parse the YAML, pick the context, check its cluster and user exist and the auth kind is
  supported, apply the address rule. Then save and **check once** (version + node count), recording ready /
  unreachable, like create-from-server (a failed check does not fail the import).
- **Replace kubeconfig**: `PUT /clusters/{id}/kubeconfig` with the same fields; only for imported clusters.
- **Locks**: no TimeOps servers back an imported cluster, so the provisioning cross-check does not apply to it.
- **Warning in the UI**: the API port (6443) must be reachable from TimeOps; opening it to the internet exposes the
  API (protected only by the client certificate) — prefer a firewall rule limited to TimeOps' address.

## API

| Method | Route | Body → success | Errors |
|---|---|---|---|
| POST | `/workspaces/{ws}/clusters/import` | `ImportClusterRequest { name, kubeconfig, context?, apiServer? }` → `ClusterResponse` | 400 `VALIDATION_FAILED` / `CLUSTER_KUBECONFIG_INVALID` (parse, unknown context, missing cluster/user, unsupported auth) / `CLUSTER_API_SERVER_REQUIRED` (loopback server, no `apiServer`), 409 `CLUSTER_NAME_TAKEN` |
| PUT | `/workspaces/{ws}/clusters/{id}/kubeconfig` | `ReplaceKubeconfigRequest { kubeconfig, context?, apiServer? }` → `ClusterResponse` | as import, + 404, 400 `CLUSTER_NOT_IMPORTED` |

`ClusterResponse` gains `source` (`server` | `kubeconfig`), `apiServer` (imported only), `context` and
`insecureTls`. The kubeconfig is never part of a response.

## UI

Clusters page: "Add cluster" becomes a menu: **From server** (existing) and **Import kubeconfig** (dialog: name,
kubeconfig in a monospace editor, API address with placeholder `https://<server-ip>:6443` and the hint to run
`sudo cat /etc/rancher/k3s/k3s.yaml`, optional context, the port warning). List and overview show an `imported`
badge and the API address; overview of an imported cluster shows the node count instead of TimeOps servers and has
**Replace kubeconfig**.

## Not in this step

SSH tunnel for imported clusters, `exec` auth plugins, editing the kubeconfig in the browser after import (replace
only), kubeconfig export.
