# Kubernetes deploy (Helm render + server-side apply)

Date: 2026-11-10. Status: **approved** 2026-11-10 (builder check done; user answered naming, generated secrets, mock pages, and approved the builder's calls: cluster nodes, run snapshot, locks, delete rules). Roadmap section 4 (deploy target), first slice.

## Intent

Deploy applications to a k3s cluster that TimeOps provisioned, without a GitOps controller: render a Helm chart (or plain YAML)
into manifests, plan the change, apply it with the Kubernetes API, wait until it is healthy, remove what the new
revision no longer contains, and show every step as a live log. Same plan → apply model as provisioning runs.

The GitOps model, done in TimeOps: `helm template` (CLI) renders, our own engine applies (server-side apply), we track
what we own. TimeOps **pushes** when the user clicks; it does not watch Git or self-heal (non-goal).

## Goals (this spec: steps 1–3)

1. **Engine `TimeOps.Kubernetes`** (new project, no DB): Helm CLI wrapper (CliWrap), renderer, manifest parser and
   ordering, API discovery, server-side apply with dry-run plan, health checks, prune.
2. **Clusters**: register a cluster **from a k3s server** TimeOps already manages; connect through an SSH tunnel; test
   the connection (server version, node count).
3. **Applications**: a application = cluster + namespace + application name + chart source + values. Runs in three modes:
   **plan**, **apply**, **uninstall**. Live log (SignalR), stored log, run history, UI pages.

## Non-goals (later steps, separate specs)

- Reading cluster resources for the UI (nodes, pods, events, config maps, secret names); pod logs.
- Pasting a kubeconfig (non-k3s or remote clusters); clusters not created from a TimeOps server.
- Charts from Git, `helm dependency build`, private Helm repositories / registry credentials.
- Secret store ("vault"): secrets referenced by name and applied as Kubernetes Secrets.
- Watching Git, auto-sync, self-heal, rollback button (re-apply an older revision's values is enough for now).
- Multi-cluster deploys of one application, permissions (RBAC), approvals.

## Anti-goals

- A value or Secret data in a log, a step message, a diff or an error.
- Changing or deleting a resource TimeOps does not own (no silent adoption, prune only what this application applied).
- Exposing the Kubernetes API (6443) to the Internet to make TimeOps work.
- Breaking provisioning runs (separate tables; shared infrastructure only where it is already generic).

## Terminology

| Term | Meaning | When |
|---|---|---|
| **Application** (the usual GitOps term) | What runs on a cluster: cluster + namespace + chart (or plain YAML) + values | now (this spec) |
| **Application run** | One plan / apply / uninstall of an application, with its log and snapshot | now (this spec) |
| **Release** (the usual CI/CD term) | A version: pick a project → Docker build → tag → deploy it to one or more applications | later |

## Decisions

| Topic | Decision |
|---|---|
| Engine project | `backend/Src/TimeOps.Kubernetes`: references **no** TimeOps project (not even Provisioning), no EF/ASP.NET. Allowed: `KubernetesClient` 21.0.8, `CliWrap`, `YamlDotNet`, `Microsoft.Extensions.*.Abstractions`. `Application` references it; Infra wires it (conversation) |
| Render | Helm **CLI** via CliWrap: `helm template <release> <chart> [--repo <url>] [--version <v>] -n <ns> -f <values file> --include-crds --kube-version <cluster version>`. Values go to a private temp file (0600, deleted). Binary: option `Kubernetes:HelmPath` (default `helm` on PATH); missing → clear error, never auto-download. The Api Docker image installs a pinned helm (v4.3.1) |
| Sources (v1) | `helm-repo` (repo URL + chart + version), `oci` (`oci://…` + version), `yaml` (plain multi-document YAML stored on the application). Version is **required** for chart sources (no "latest") |
| Apply | Server-side apply (`application/apply-patch+yaml`), `fieldManager: timeops`, `force: true` only on objects TimeOps owns |
| Plan | Same apply with `dryRun=All`; result per object: **create**, **update** (list of changed field paths, never values), **unchanged**, **conflict** (exists, not owned), **prune** (in previous inventory, not in this render) |
| Ownership | Every applied object gets label `timeops.io/app=<app id>` and annotation `timeops.io/revision=<n>`. An existing object **without** that label is a **conflict**: plan shows it, apply fails, unless the application has `adoptExisting: true` |
| Inventory and prune | After a successful apply the application stores its **inventory** (list of group/version/kind/namespace/name, JSON, bounded). Prune = previous inventory − current render. Namespaces and CRDs are **never pruned** (data loss); they are listed as "kept". Uninstall = delete the whole inventory (except namespaces/CRDs), reverse order |
| Order | Namespace → CRD (wait `Established`) → ServiceAccount/Role/RoleBinding/ClusterRole/ClusterRoleBinding → Secret/ConfigMap → PVC → Service → Deployment/StatefulSet/DaemonSet/Job/CronJob → Ingress → everything else (custom resources last) |
| Namespace | Application namespace is created when missing (owned like other objects only if TimeOps created it; never pruned) |
| Helm hooks | `helm.sh/hook: test*` → skipped. `pre-install`/`pre-upgrade` → applied first and waited; `post-install`/`post-upgrade` → applied after the main objects are healthy. An existing hook Job is deleted before re-applying (Jobs are immutable). Hook objects are not part of the inventory (not pruned) |
| Health | Deployment (object): observed generation ≥ generation, updated = available = desired replicas. StatefulSet: ready = desired, current revision = update revision. DaemonSet: number ready = desired. Job: succeeded ≥ 1 (failed → Degraded). PVC: Bound. Others: healthy when applied. Timeout per application (`timeoutSeconds`, default 300, 30–3600); progress logged ("2/3 ready") |
| Errors on apply | Immutable field errors and validation errors fail the step with the API server's message (no automatic delete/recreate in v1) |
| Cluster connection | Cluster created **from a server** (status ready, k3s detected in facts). Per run: SSH with the server's pinned host key and stored credential, `sudo -n cat /etc/rancher/k3s/k3s.yaml` (kubeconfig **not stored**), SSH.NET `ForwardedPortLocal` 127.0.0.1:<random> → 127.0.0.1:6443, kubeconfig server URL rewritten to the local port (k3s certificate already has 127.0.0.1). Closed when the run ends. Connector lives in Infra (joins Provisioning SSH + Kubernetes engine) |
| Cluster aggregate | The roadmap's `Cluster` (N nodes from the start): `clusters` + `cluster_nodes` (server id, role `server`/`agent`). v1 creates a **single-node** cluster from one k3s server (one `server` node); the connection uses the first `server` node. `cluster.yaml` / multi-node provisioning later reuse the same aggregate (builder check; builder's call) |
| Run snapshot | Each run stores what it ran: source type, repo url, chart, version, values yaml, plain yaml (same bounds as the application). The worker executes the **snapshot**, so editing a application while a run is queued is safe. "Run again from run X" = start a run with that run's snapshot (the rollback story) (builder's call) |
| Locks | One active application run **per cluster** (unique filtered index on `cluster_id`; `jobs.md` "one apply per cluster"); a second start → 409 `APP_CLUSTER_BUSY` naming the active run. Starting a provisioning run on a server that backs a cluster with an active application run, or a application run while one of the cluster's servers has an active provisioning run → 409 (service check, documented as best effort across tables) (builder's call) |
| Delete rules | Application delete: allowed after an uninstall or before any apply; otherwise `?forget=true` removes it from TimeOps **without touching the cluster** (confirm in UI). Cluster delete: 409 `CLUSTER_HAS_APPLICATIONS` while applications exist. Server delete: 409 while it is a node of a cluster (builder's call) |
| Runs | **Separate tables**: `application_runs`, `application_run_logs` (chunked like `provision_run_logs`). Same lease/owner/interrupted rules (`.claude/rules/jobs.md`). One active run per application. Reuse: `IRunLogBuffer`, `IRunEvents`, `/hubs/runs` (subscribe gains the run kind), chunk writing extracted into a shared helper (conversation) |
| Run steps | 1 Connect, 2 Render, 3 Plan, 4 Apply (skipped in plan), 5 Wait for health, 6 Prune — uninstall: 1 Connect, 2 Delete, 3 Wait for deletion |
| Values | `values_yaml` (≤ 64000) is stored and shown; like profiles, **it must not hold secrets** (UI warning; secrets come with the vault spec). Values are never logged |
| Generated secrets | Charts that generate random values (`randAlphaNum`) or `lookup` existing Secrets render new data on every `helm template`. For a `Secret` TimeOps owns that **already exists**, existing data keys **keep the cluster's value**; only new keys are added (plan shows them as "kept"). An application flag `overwriteSecrets: true` applies rendered values as they are. Real secrets come later from the vault (user's decision) |
| Secret diffs | For `Secret` objects plan shows only changed **key names** |
| Revision | `applications.revision` increments on each successful apply; runs record the revision they applied |
| API | `/workspaces/{ws}/clusters` (list, get, `POST from-server {serverId, name}`, `POST {id}/test`, delete); `/workspaces/{ws}/applications` (list paged/sorted like servers, get, create, update, delete — delete only when the last run was an uninstall or nothing was ever applied); `POST /applications/{id}/runs {mode}`; `/application-runs` list/get/logs/cancel |
| Naming | The managed install is an **Application** (the usual GitOps term): UI page **Applications** (global menu, filter by cluster; the cluster context links to its applications), API `/applications`, tables `applications`/`application_runs`/`application_run_logs`. C# entities `App`/`AppRun`/`AppRunLog` (an `Application` class would clash with the `TimeOps.Application` namespace); error codes `APP_*`. **"Release" is reserved** for the later CI/CD-style concept: a version (project → Docker build → tag) deployed to one or more applications (user's decision) |
| Mock cluster pages | Real clusters replace the clusters/kube mocks: a real cluster shows a simple overview (version, nodes, applications); Nodes/Pods/Events/other resource pages show "coming with cluster resources" until that spec; the mock services are removed (user's decision) |
| UI | Clusters page: real data for clusters (list, "Add from server", test). Applications: list page (standard list), detail (source, version, values in CodeMirror, Plan / Apply / Uninstall, run history), run page reusing the provisioning run components (steps, live log, plan table with create/update/unchanged/conflict/prune) |

## Domain / DB

- `Cluster` (workspace): name (unique per workspace), kube version, node count, status (`unknown`/`ready`/
  `unreachable`) + reason, last checked at, audit. `ClusterNode` (child): server id (FK, restrict), role
  (`server`/`agent`); v1 always one `server` node.
- `App` (workspace; UI/API/table name "application"): cluster id (FK), name (application name, DNS-1123 ≤ 53, unique per cluster+namespace),
  namespace (DNS label), source type, repo url, chart, version, yaml (for `yaml` source, ≤ 64000), values yaml
  (≤ 64000), adopt existing, timeout seconds, revision, inventory json (bounded), last run id, audit.
- `AppRun`: application id, mode (plan/apply/uninstall), status (queued/running/succeeded/failed/cancelled/
  interrupted), owner + lease, **snapshot** (source type, repo url, chart, version, values yaml, yaml), counts (created/updated/unchanged/conflict/pruned/failed), revision, error message,
  triggered by, queued/started/finished at, log summary (last seq, bytes, truncated).
- `AppRunLog`: chunks (seq from/to, content), as provisioning.
- Migrations for SQLite and Postgres; `docs/database.md` updated (tables, indexes with the query each serves).

## Engine API (shape, names may be refined in the plan)

- `IManifestRenderer.RenderAsync(RenderRequest, ct) → RenderResult(Manifests, HelmVersion)`.
- `ManifestParser.Parse(yaml) → IReadOnlyList<Manifest>`; `Manifest(ApiVersion, Kind, Name, Namespace?, Json, IsHook, HookPhase?)`.
- `IClusterSession` (from kubeconfig YAML): `IKubernetes Client`, `ResourceDiscovery`.
- `IManifestApplier.PlanAsync / ApplyAsync / UninstallAsync(session, manifests, inventory, options, IApplyReporter, ct)`.
- `IApplyReporter`: step started/finished, line(text), object result.

## Tests

- Engine unit tests: parser (multi-doc, comments, empty docs, hooks), ordering, Helm CLI with a fake helm script
  (args, values file permissions, failure → error), diff rules (Secret keys only), prune set rules (namespaces/CRDs
  kept), health evaluation per kind. Apply against a fake Kubernetes API (stub HTTP server or `IKubernetes` fake).
- Integration (Api): cluster from server (fake SSH + fake connector), application CRUD/validation, runs plan/apply/
  uninstall through the worker with a fake engine session, log stream over SignalR, conflict without adoption.
- Optional E2E (env var): real k3s + real helm, deploy a small public chart, re-apply unchanged, change values,
  uninstall.

## Docs

`docs/kubernetes.md` (new: model, ownership, prune rules, hooks, health, connection), `docs/api/clusters.md`,
`docs/api/applications.md`, `docs/database.md`, `docs/ui.md`, `docs/roadmap.md` (section 4), `AGENTS.md` (project and
dependency rules for `TimeOps.Kubernetes`), `.claude/rules/kubernetes.md` (new topic rules).

## Left to the builder

Exact class names and file layout inside the engine; JSON diff algorithm (must ignore server-set metadata and status);
discovery caching; log wording; UI layout details within the existing list/run page patterns.
