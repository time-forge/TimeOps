# Kubernetes deploy (applications)

How TimeOps deploys Helm charts and plain YAML to clusters. Design and decisions:
`docs/superpowers/specs/2026-11-10-kubernetes-deploy-design.md`. API: `docs/api/clusters.md`,
`docs/api/applications.md`. Rules for code: `.claude/rules/kubernetes.md`.

## Terminology

| Term | Meaning |
|---|---|
| **Cluster** | A Kubernetes cluster built from TimeOps servers (`clusters` + `cluster_nodes`). v1: single-node k3s created from one ready server |
| **Application** (Argo CD's term; C# `App`) | What runs on a cluster: cluster + namespace + chart (or plain YAML) + values |
| **Application run** | One plan / apply / uninstall of an application, with its log, steps, per-object results and a **snapshot** of what it ran |
| **Release** | Reserved for later: a version (project → Docker build → tag) deployed to one or more applications |

## Model

```
Cluster ──< ClusterNode >── Server          (a server is in at most one cluster)
   │
   └──< Application ──< (history) Application run ──< log chunks
             inventory_json: the objects TimeOps owns (prune / uninstall set)
```

- An application is identified by **cluster + namespace + name**; they never change (they identify its objects).
- `revision` increments on every successful apply; each run records the revision it wrote.
- Runs execute their **snapshot** (source type, repo URL, chart, version, values, YAML), so editing an application
  while a run is queued is safe. "Run again from run X" (rollback) starts a run with X's snapshot.

## Engine (`backend/Src/TimeOps.Kubernetes`)

No DB, no ASP.NET, no other TimeOps project. Used by Infra; a future CLI can use it directly.

| Area | Type | What it does |
|---|---|---|
| Connection | `ClusterSession.FromKubeconfig(yaml, serverOverride)` | KubernetesClient session; `Rest` (generic GET / apply / DELETE), `Discovery` (kind → resource, cached per group/version) |
| Render | `HelmTemplateRenderer` (`IManifestRenderer`) | `helm template <release> <chart> [--repo] --version -n <ns> -f <values file> --include-crds --kube-version <cluster>` via CliWrap; values in a 0600 temp file, deleted after; plain YAML parsed without helm |
| Parse | `ManifestParser` | Multi-document YAML → `Manifest` (apiVersion, kind, name, namespace, JSON body, Helm hook) |
| Apply | `ServerSideApplier` (`IManifestApplier`) | Plan, apply, health, prune, uninstall (below) |
| Health | `HealthChecks`, `HealthWaiter` | Per-kind health, polled every 2 s within the application's timeout |

## Connection

`Infra/Kubernetes/ClusterConnector` routes by `clusters.source`.

**Imported (`kubeconfig`)**: the user pastes a kubeconfig (Lens-style, e.g. `sudo cat /etc/rancher/k3s/k3s.yaml`).
`KubeconfigInspector` checks it before it is stored: the context exists, the user authenticates with embedded data
(client certificate or token; `exec`/`auth-provider` plugins and file paths are refused), and a loopback server needs
an API address. Stored through `ISecretProtector` (purpose `kubeconfig`), decrypted per session, never returned or
logged. Reached directly; TLS verified against the kubeconfig's CA chain (KubernetesClient skips the host-name check when a CA is given; a
failed verification gets a hint: wrong CA, or `--tls-san` when no CA is given).
Node count comes from the API. No TimeOps nodes, so the provisioning cross-check does not apply.

**From a server (`server`)**: the platform never stores the kubeconfig. Per check or run
(`Infra/Kubernetes/SshTunnelClusterConnector`):

1. SSH to the cluster's first `server` node with its **pinned host key** and stored credential.
2. `sudo -n cat /etc/rancher/k3s/k3s.yaml` (fixed script; needs passwordless sudo for the SSH user; `root` reads it
   without sudo) — kept in memory. Any failure to connect, read or parse it is a 502 (`CLUSTER_UNREACHABLE` /
   `CLUSTER_KUBECONFIG_UNREADABLE`), never a 500.
3. SSH.NET local forward `127.0.0.1:<random>` → node `127.0.0.1:6443` (loopback only; the k3s certificate covers
   127.0.0.1).
4. The kubeconfig's server URL is replaced with the local port. Disposing the session closes the API client, the
   forward and the SSH connection.

## Plan and apply

- **Server-side apply** only: `PATCH application/apply-patch+yaml`, `fieldManager=timeops`, `force=true`.
  **Plan** sends the same requests with `dryRun=All` (never a write or delete).
- **Order**: Namespace → CRD → ServiceAccount → Role/ClusterRole → bindings → Secret/ConfigMap → PVC → Service →
  workloads → Ingress → everything else (custom resources last). Deletes use the reverse order.
- **Namespace**: the application namespace is created when missing (not part of the inventory; never pruned).
- **CRDs**: after the CRDs of a render are applied, TimeOps waits until they are `Established`, refreshes discovery,
  then applies the custom resources. In plan, custom resources of CRDs in the same render are listed as "create".
- **Ownership**: every object gets label `timeops.io/app=<application id>` and annotation `timeops.io/revision=<n>`.
  An existing object without the label is a **conflict** (plan shows it; apply fails) unless the application has
  `adoptExisting`. An object labelled for another application is always a conflict. An apply run plans first and
  **writes nothing** when the plan found a conflict.
- **Diff**: changed field paths between the live object and the dry-run result (`spec.replicas`,
  `spec.template.spec.containers[0].image`), ignoring server-set metadata, `status` and the revision annotation.
  **Never values**; for Secrets only key names (`data.password`).
- **Generated secrets**: charts that generate random values render new Secret data on every render. For a Secret
  TimeOps owns that exists, existing data keys **keep the cluster's value**; new keys are added (the object result says
  "kept from the cluster: …"). `overwriteSecrets` applies rendered values as they are. `stringData` is folded into
  `data` first.
- **Helm hooks**: `test*` hooks are skipped. `pre-install` / `pre-upgrade` hooks are applied before the main objects
  and waited for; `post-install` / `post-upgrade` after the main objects are healthy. An existing hook Job is deleted
  first (Jobs are immutable). Hooks are not part of the inventory. Install and upgrade are not told apart: a
  `pre-install`-only hook (e.g. a one-time database init Job) runs again on every apply.
- **Health**: Deployment (observed generation current, updated = available = desired), StatefulSet (ready = desired,
  current revision = update revision), DaemonSet (ready = desired), Job (succeeded ≥ 1; failed = degraded), PVC (Bound),
  CRD (Established); other kinds are healthy once applied. Progress is logged when it changes ("1/3 ready").
- **Errors**: immutable-field and validation errors fail the run with the API server's message (Secrets: the reason
  only, the message can quote data). For other kinds the server's message is kept because it is needed to fix the
  manifest; it can quote a field value (e.g. an env value from the chart's values), one more reason values must not
  hold secrets. No automatic delete/recreate.
- **Aborts**: a cancel, a lost tunnel or a client timeout after the first write still records inventory = previous ∪
  applied (the run ends cancelled, interrupted or failed "connection to the cluster was lost").

## Prune and uninstall

- **Prune** (after a healthy apply) = previous inventory − current render, in reverse order.
- **Uninstall** = delete the whole inventory, reverse order, then wait until it is gone.
- Both **never** delete a Namespace or a CustomResourceDefinition (data loss): they are listed as "kept". Objects whose
  `timeops.io/app` label no longer names this application are kept too; objects already gone count as deleted.
- A failed or aborted apply leaves inventory = previous ∪ what it already applied, so nothing applied is forgotten.
- An application cannot be deleted or forgotten while one of its runs is queued or running (`APP_RUN_ACTIVE`).

## Runs

| Mode | Steps |
|---|---|
| plan | Connect, Render, Plan |
| apply | Connect, Render, Plan, Apply, Wait for health, Prune |
| uninstall | Connect, Delete, Wait for deletion |

- Same rules as provisioning runs (`.claude/rules/jobs.md`): the table is the source of truth, owner + lease,
  interrupted on lease expiry, never re-run automatically. Worker: `AppRunWorker` (Api). `Provisioning:MaxConcurrentRuns`
  applies to each worker separately: up to that many provisioning runs **and** that many application runs at once.
- **Locks**: one active application run per **cluster** (unique filtered index); a second start → 409
  `APP_CLUSTER_BUSY`. An application run is refused while a provisioning run is active on a cluster node
  (`APP_SERVER_BUSY`), and a provisioning run is refused on a node of a cluster with an active application run
  (`RUN_CLUSTER_BUSY`) — a best-effort check across two tables.
- Logs: chunked like provisioning, live over `/hubs/runs` (`SubscribeApp`). Lines, step messages and object results
  never contain values or Secret data.

## Delete rules

- Application: delete when nothing is deployed (never applied, or uninstalled); otherwise only **forget**
  (`?forget=true`): removed from TimeOps, the cluster is not touched. Run history stays.
- Cluster: refused while it has applications (`CLUSTER_HAS_APPLICATIONS`). Nothing on the server changes.
- Server: refused while it is a node of a cluster (`SERVER_IN_CLUSTER`).

## Requirements and limits

- The Api host needs the **helm CLI** (`Kubernetes:HelmPath`, default `helm` on PATH; `Kubernetes:TimeoutSeconds`,
  default 120, 5–900). Missing helm → the render step fails with a clear message; TimeOps never downloads it. Plain
  YAML applications need no helm. (No Docker image exists yet; when it does, it installs a pinned helm.)
- Chart sources need a pinned version (`latest` is rejected). OCI charts: `repoUrl` is the `oci://` reference
  (plus `chart` when given). Private repositories / registries need credentials: not supported yet.
- Values are stored and shown; they must not hold secrets (a secret store comes later).
- Bounds: values and YAML 64,000 characters; inventory 256,000; object results per run 256,000 (trimmed, flagged).

## Next

Cluster resources in the UI (nodes, pods, events, logs), an SSH tunnel for imported clusters, charts
from Git, a secret store (vault), multi-node clusters, and releases.
