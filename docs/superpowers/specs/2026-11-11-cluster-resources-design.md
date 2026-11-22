# Cluster resources (Lens-style browsing and basic actions)

Date: 2026-11-11. Status: **built** (reviewed with the user; implementation notes in "Built" at the end). Builds on
`2026-11-10-kubernetes-deploy-design.md` (clusters, applications, runs) and `2026-11-10-kubeconfig-import-design.md`
(imported clusters, direct connection).

## Why

The cluster pages (Nodes, Pods, Events, Deployments, ConfigMaps, …) exist in the navigation but show "Coming with
cluster resources". TimeOps can deploy to a cluster but cannot show what runs on it or act on it. This spec adds
read access to a fixed set of kinds plus the everyday actions of a Lens-style tool: delete, restart, scale, edit YAML,
read pod logs.

## Research: KubernetesClient 21.0.8

Checked against the package's own XML docs (`~/.nuget/packages/kubernetesclient/21.0.8`).

| Need | Package support | Notes |
|---|---|---|
| List / get / delete | Typed clients (`CoreV1`, `AppsV1`, …) + `ClientSets` | Any kind: our `KubeRest` + `ResourceDiscovery` (the package has no generic client) |
| Patch / replace | `Patch*Async(V1Patch)` (merge, strategic, JSON, apply), `Replace*Async` | |
| Logs | `ReadNamespacedPodLogAsync(container, follow, tailLines, sinceSeconds, previous, timestamps, limitBytes)` | Returns a stream |
| Scale | `Patch/ReplaceNamespaced{Deployment,StatefulSet}ScaleAsync` | |
| Evict | `CreateNamespacedPodEvictionAsync` | Honours PDBs (drain, later) |
| Metrics | `GetKubernetesPodsMetricsAsync` / `GetKubernetesNodesMetricsAsync` | Needs metrics-server (bundled with k3s) |
| Watch | `WatchList*Async` → `IAsyncEnumerable<(WatchEventType, T)>` | No informer/cache: resume and 410 handling are ours (later) |
| Exec / attach / port-forward | `WebSocketNamespacedPodExecAsync`, `…AttachAsync`, `…PortForwardAsync`, `StreamDemuxer` | `ClientWebSocket`, **outside** the `HttpClient` handler pipeline (our stub handlers and any handler-level TLS logic do not apply); protocol `v4.channel.k8s.io` only (no stdin half-close) (later) |
| Not in the package | rollout restart / undo, drain, cp | restart = patch annotation; others later |

## Decisions (user)

| Topic | Decision |
|---|---|
| Scope v1 | Read a fixed set of kinds + delete, restart, scale, edit YAML, pod logs (no follow) |
| Later | Port-forward, watch (realtime), generic kinds and CRDs, permissions per role (exec / shell: built, see "Pod shell") |
| Refresh | **Polling** (TanStack Query `refetchInterval`), no watch |
| Connection | Every Kubernetes call goes through the one shared `IClusterConnector` → `IClusterSession`. **Server clusters connect directly** to `https://<node>:6443` with a stored kubeconfig, like imported clusters. `SshTunnelClusterConnector` stays in the code for later reuse, no longer the default path |
| Managed objects | Editing an object deployed by TimeOps (label `timeops.io/app`) is allowed, with a warning |

## Builder's calls (to check)

### 1. Direct connection for server clusters

- **Storing the kubeconfig**: the k3s kubeconfig (cluster-admin client certificate) is read over SSH once
  (`K3sKubeconfig.ReadAsync`, as today), checked by `KubeconfigInspector` and stored like an imported one
  (`ISecretProtector`, purpose `kubeconfig`, never returned or logged). Same risk level as imported clusters, which
  already store one.
- **When it is read**: on create-from-server; on **Refresh credentials** (new action, server clusters only); and as a
  **backfill** the first time a server cluster without a stored kubeconfig is opened (clusters created before this
  change). No automatic SSH fallback on other failures.
- **API address**: `ApiServer = https://{server.Host}:6443` (IPv6 literal in brackets). The k3s certificate does not
  cover the public address, but the kubeconfig carries the CA, and KubernetesClient checks the chain only, so TLS
  passes without `--tls-san` (same as imported clusters today). The k3s profile already opens 6443 in ufw.
- **Failures**: 6443 unreachable or TLS / 401 (certificate rotated, cluster reinstalled) → `CLUSTER_UNREACHABLE`
  with a hint: "check that TimeOps can reach port 6443, or use Refresh credentials".
- **Entity**: `Cluster.StoreServerKubeconfig(ciphertext, apiServer, contextName, actor, now)` for `Source = Server`
  (`ReplaceKubeconfig` keeps refusing server clusters: the user does not paste one). Doc comments that say "never
  stored" are updated. **No schema change**: `kubeconfig_ciphertext`, `api_server`, `context_name`, `insecure_tls`
  already exist on `clusters` in both migration snapshots, with no constraint tying them to `source`; only their
  meaning changes (`docs/database.md`).
- **Connector**: `ClusterConnector.OpenAsync` opens every cluster from its stored kubeconfig; a server cluster
  without one goes through the backfill first. The provisioning cross-check for server clusters is unchanged.

### 2. Kinds (fixed catalog, matching `config/navigation.ts`)

| Section | Kinds | Actions |
|---|---|---|
| Cluster | Nodes, Namespaces, Events | read only (cordon / drain / namespace delete later) |
| Workloads | Deployments, Pods, StatefulSets, DaemonSets, Jobs | Pods: delete, logs. Deployments / StatefulSets: scale, restart. DaemonSets: restart. Jobs: delete. All: view and edit YAML |
| Network | Services, Ingresses | delete, view and edit YAML |
| Config & storage | ConfigMaps, Secrets, PVCs | ConfigMaps and PVCs: delete, view and edit YAML. Secrets: see 4 |

The catalog (page slug → apiVersion, kind, plural, namespaced) lives in the engine (`TimeOps.Kubernetes/Resources/`),
so the Api only accepts known kinds (`CLUSTER_RESOURCE_KIND_UNKNOWN`).

### 3. Writes and field ownership

- **Edit YAML** = `PUT` (replace) with the object's `resourceVersion`: a concurrent change gives **409
  `CLUSTER_RESOURCE_CONFLICT`** ("changed since you opened it; reload"). The editor shows the object without `managedFields`,
  `status` and the `last-applied-configuration` annotation; the server puts `resourceVersion` back from the request
  and keeps the object's existing `last-applied-configuration` annotation (so a later client-side `kubectl apply` still
  works).
- **Restart** (Deployment, StatefulSet, DaemonSet): strategic-merge patch of the pod template annotation
  `kubectl.kubernetes.io/restartedAt` (what `kubectl rollout restart` does). **Scale**: merge patch of the `/scale`
  subresource, `0 ≤ replicas ≤ 1000`.
- **Delete**: background propagation (as `KubeRest.DeleteAsync` today), with an optional `uid` precondition
  (`?uid=`, `preconditions.uid`): an object recreated under the same name answers 409 `CLUSTER_RESOURCE_RECREATED`
  and stays. **Bulk delete** (added 2026-11-11): rows are selected on the current page; the frontend sends one
  `DELETE` per object (at most 5 in parallel, always with `uid`) and shows one result toast. No batch endpoint: the
  existing service, audit and errors are reused per object.
- **Field manager `timeops-ui`** for every UI write, distinct from `timeops` (deploy). So server-side apply on the next
  deploy only takes back the fields the application's manifests set (`force=true`); fields added by hand survive and
  are not pruned by the deploy.
- **Warning wording** (managed objects): "Managed by application *X*. Fields set by the application are restored on its
  next deploy." It appears before edit, scale and restart. For delete it says "The application recreates it on its next
  deploy". The response carries `appId` (from the label) so the UI can link to the application.

### 4. Secrets and sensitive output (enforced by the Api, not the UI)

- Secret list and detail return **key names, type and sizes only**. The engine strips `data`, `stringData`, the
  `kubectl.kubernetes.io/last-applied-configuration` annotation (it holds the whole Secret in clear text after a
  client-side `kubectl apply`) and `managedFields` before anything leaves it. This includes Helm release Secrets
  (`sh.helm.release.v1.*`, which hold the chart values).
- **Secret YAML is read-only** in v1 (`CLUSTER_RESOURCE_READ_ONLY` on PUT); delete is allowed. Reveal or edit values comes with
  permissions.
- The same stripping of `last-applied-configuration` applies to every kind's YAML (ConfigMaps can hold credentials
  too, but their data is shown: that is what the page is for).
- **Pod logs pass through only**: never logged, never stored (same rule as the terminal). Capped with `tailLines`
  (default 500, max 5000) and `limitBytes` (1 MiB).

### 5. Lists: everything up to a cap, filtered in the browser (deviation)

The repository standard is server-side paging, search and sort (`PagedResponse<T>`). The Kubernetes API has only
`limit` / `continue`, no search or sort. Resource lists therefore return **all items of a kind** (optionally one
namespace, `?namespace=`), reading pages of 500 up to **2000 items**, with `truncated: true` beyond that. Search,
sort and paging happen in the browser with the same `ListPage` / `DataListCard` components. This deviation goes into
`.claude/rules/frontend.md` and `docs/ui.md`.

### 6. Polling

- List pages refetch every **5 s** while the tab is visible (`refetchIntervalInBackground: false`). The header's
  **Live** toggle (KubeLens) pauses and resumes it. Detail and YAML do not poll while the editor is open.
- Each request opens a direct session and disposes it. That costs one TLS handshake per request, with no SSH. Reusing
  `HttpClient` per cluster comes later if it is needed.
- **Metrics** (pod and node CPU / memory): read from `metrics.k8s.io` with the list. If metrics-server is missing (404 /
  503), the columns show "—", and the list still succeeds.

### 7. Layers

```
TimeOps.Kubernetes/Resources/   catalog, summaries (JsonObject → typed summary per kind), sanitizer (secrets,
                                managedFields, last-applied), restart / scale patch bodies; pure, unit-tested
TimeOps.Kubernetes/Connection/  KubeRest gains LIST (+ continue), PUT (replace), PATCH (merge / strategic), GET text (logs)
Application/Features/ClusterResources/   IClusterResourceService (list per kind, get, get YAML, replace, delete),
                                         IWorkloadService (restart, scale), IPodLogService (read logs);
                                         ClusterResourceErrors; validators
Infra/Services/ClusterResources/         implementations: load cluster → connector → engine
Api/Endpoints/ClusterResourceEndpoints.cs
```

No persistence: nothing about resources is stored. Engine boundary unchanged (no TimeOps references).

## API

Built as documented in `docs/api/cluster-resources.md` (base `/api/v1/workspaces/{ws}/clusters/{clusterId}/resources`):
one typed list route per kind (`GET /pods`, `GET /deployments`, …), and object routes `GET /{kind}/{name}/yaml`,
`PUT /{kind}/{name}`, `DELETE /{kind}/{name}`, `POST /{kind}/{name}/restart`, `POST /{kind}/{name}/scale`,
`GET /pods/{name}/logs`, all with `?namespace=`. Error codes carry the feature prefix `CLUSTER_RESOURCE_` (convention
test). Server clusters gain `POST /clusters/{id}/refresh-credentials` (`CLUSTER_NOT_FROM_SERVER` for imported ones).

## UI

Ported from the KubeLens reference (`~/Downloads/k8s`), element for element, with the deviations below.

- **Pages**: Nodes, Namespaces, Events, Deployments, Pods, StatefulSets, DaemonSets, Jobs, Services, Ingresses,
  ConfigMaps, Secrets, PVCs replace the placeholders. The columns follow the reference views (`PodsView`,
  `DeploymentsView`, `ServicesView`, `ConfigMapsView`, `NodesView`, `EventsView`). Kinds that have no reference view use
  the same table style. The `?ns=` filter applies to all of them.
- **Row actions**:
  - Pods: logs, YAML, delete. The reference's "Restart pod" is delete for a pod that has an owner.
  - Deployments: scale (dialog), restart, YAML.
- **YAML editor**: port of `YamlEditorModal` (Monaco or the existing editor component). Its button reads "Save"
  instead of "kubectl apply" (it replaces, see 3). The managed warning appears in it.
- **Logs**: a **Sheet**, not the reference's bottom dock. `docs/ui.md` "No bottom dock" already records that dock's
  removal. The Sheet keeps the reference's features that fit polling: container picker, previous, timestamps, wrap,
  search, download. "Live" refetches the tail every 5 s.
- **Deviations to list in `docs/ui.md`**:
  - Secrets have no Reveal or Copy-value: key names only (4).
  - No shell or port-forward buttons yet.
  - Logs open in a Sheet with polling instead of a streaming dock.

## Docs and conventions to update with the implementation

- `AGENTS.md` Decisions, row "Kubeconfigs". Today: server clusters never stored. New: stored encrypted, read over SSH
  once, connected directly.
- `.claude/rules/kubernetes.md`:
  - connector paragraph
  - new "Resources" section (sanitizer rule, `timeops-ui` field manager, Secret read-only, logs pass-through)
- `.claude/rules/frontend.md`: the client-side list exception (5).
- `docs/kubernetes.md`: the "From a server" connection steps, and a new resources section.
- `docs/database.md`: the meaning of the kubeconfig columns for server clusters.
- `docs/ui.md`: routes, port status and deviations.
- `docs/api/`: a new `cluster-resources.md`.
- `docs/roadmap.md`: mark cluster resources and record what stays for later.

## Tests

- **Engine** (`TimeOps.Kubernetes.Tests`, stub API `DelegatingHandler`):
  - the catalog
  - summaries per kind
  - the sanitizer: Secret `data`, `stringData`, last-applied and Helm release Secrets never leave it
  - LIST with `continue` and the cap
  - PUT with `resourceVersion` → 409 mapping
  - restart and scale patch bodies
- **Integration** (`ClusterApiFactory`). Server clusters now open directly, so the harness changes:
  - `FakeSshConnector` serves `k3s.yaml` **once** (create / backfill / refresh).
  - After that, sessions come from `StubKubernetesApi` through `IClusterSessionFactory`, with no tunnel.
  - Add a test that a second open does not touch SSH.
  - Add a test for the backfill of a server cluster without a stored kubeconfig.
  - Add a test that refresh credentials replaces the ciphertext.
- **Frontend**: list pages against the generated types; the managed warning; Secret pages show no values.

## Built (differences from the draft above)

- No separate detail endpoint: the reference has no detail drawer; the YAML dialog is the detail view. Its response
  carries `appId` / `appName` for the managed warning.
- Summaries are mapped in Application (`Features/ClusterResources/ResourceSummaries`), not in the engine: the engine
  cannot reference Contracts. The engine keeps the catalog, sanitizer, edit preparation, patches, metrics, YAML writer.
- Lists read the namespace list once a minute for the filter (not on the Live interval). Nodes also list every pod to
  count pods per node.
- The **Live** toggle sits on each resource page (shared state), not in the header (the header badge is the data-source
  indicator).
- Logs are an envelope `PodLogResponse { text }`, not `text/plain`, like every other response.
- Secret YAML shows `data` keys with `"(hidden, N bytes)"` instead of dropping `data`, so the read-only YAML still names
  the keys.

## Phase 2: Secret detail and audit log (decided 2026-11-11)

### Decisions (user)

| Topic | Decision |
|---|---|
| Detail | A **Detail** row button (next to Edit YAML and Delete) opens a Lens-style sheet: Properties, Events, Data. Secrets first; ConfigMaps added 2026-11-22 (values shown, edited per key, `resource.update`); other kinds after review |
| Values | Never in lists. Masked by default; the first eye click loads **all values of the Secret in one call**. Decoded text in the sheet; YAML edit keeps `data` in base64 like kubectl / Lens |
| Edit | Values are edited in the sheet (Save) or as YAML (Edit). Everyone may read and change them for now; permissions are added later as endpoint policies |
| Audit | One `audit_events` table for the whole platform, written by `IAuditService` from any feature. Sorted by date only (newest first) |

### Builder's calls

- **Routes** (under `/workspaces/{ws}/clusters/{clusterId}/resources`):
  - `GET /{kind}/{name}/detail` returns Properties, Events (`fieldSelector=involvedObject.uid=`) and `appId` / `appName`. Secrets add their type, key names and sizes, and the keys a TimeOps application fills from a workspace secret. **No values.** The route is generic, so other kinds reuse it.
  - `GET /secrets/{name}/data` returns every value decoded (UTF-8; binary keys are flagged and carry no text) plus the `resourceVersion`. It sends `Cache-Control: no-store` and is audited as `secret.reveal`.
  - `PATCH /secrets/{name}/data` takes `{ resourceVersion, set, remove }`. The server sends a merge patch with `metadata.resourceVersion`, so a stale version answers 409. It is audited as `secret.update`, with key names only.
  - Secret YAML (`GET /{kind}/{name}/yaml`) now returns the real `data` (base64) and is audited as a reveal. Secrets become editable (`PUT`).
- **Workspace-secret keys:** the keys a TimeOps application fills from `${{ secrets.X }}` are the keys of its managed Secret and the `stringData` keys of a Secret in a YAML source. These get a per-key warning: "The next apply writes workspace secret X". Helm sources get the generic managed-object warning.
- **Audit table** `audit_events` (append-only, no FK, so history survives deletes). Columns:
  - `id` (v7) and `occurred_at`
  - `workspace_id?` (null for installation events)
  - `category` (enum) and `action` (constants in `AuditActions`)
  - `outcome` (`succeeded` / `failed` / `denied`)
  - `actor_user_id?` and `actor_name` (snapshot)
  - `cluster_id?`
  - `target_type`, `target_key` and `target_name`. `target_key` is a natural key such as `Secret/default/db`, so history survives a delete and recreate; the uid goes in `details`.
  - `details` (JSON, at most 4000 characters, **never values**) and `trace_id`
- **Indexes**, all ending in `occurred_at` so a time range plus `LIMIT` stops early:

  | Index | Serves |
  |---|---|
  | `(workspace_id, occurred_at, id)` | Feed and keyset cursor |
  | `(workspace_id, category, occurred_at)` | Filter by category |
  | `(workspace_id, actor_user_id, occurred_at)` | Filter by actor |
  | `(workspace_id, cluster_id, occurred_at)` | Filter by cluster |
  | `(workspace_id, target_type, target_key, occurred_at)` | Object history |
  | `(workspace_id, occurred_at) WHERE outcome <> 'succeeded'` | Failed and denied events only |
  | `(occurred_at)` | Retention and the system-wide view |

  The reading API and the page come later. They will use: newest first only, a cursor rather than offset or total, and a time range on every query (default 7 days). Search will be a contains match inside that range.
- **Writing:**
  - `IAuditService.RecordAsync(AuditEntry)` saves at once. A failure is logged, never thrown, because the audited action already happened.
  - Reveals are recorded **before** the values are returned.
  - The actor comes from `ICurrentActor` (port in Application, `HttpContext` implementation in Api). Workers and tests fall back to `System`.
  - Reads (lists, polling, views) are not audited, except reveals.
- **Audited now:**
  - `secret.reveal` and `secret.update`
  - `resource.update` (YAML) and `resource.delete`
  - `workload.restart` and `workload.scale`

## Pod shell (exec), added 2026-11-11

Decided after v1: a shell in a pod's container, reusing the server terminal.

| Topic | Decision |
|---|---|
| Transport | The existing hub `/hubs/terminal` gets `OpenPod`; `Input`, `Resize`, `Close`, events, limits, idle timeout and logout are shared with SSH sessions (one session store, one limit). A separate hub would duplicate all of it; per-method policies cover different permissions later |
| Engine | `TimeOps.Kubernetes/Exec`: `IPodShellOpener` (port, faked in integration tests) → `WebSocketPodShell` over KubernetesClient's exec WebSocket and `StreamDemuxer` (tty, stdin, stdout, status channel, resize channel) |
| Command | Fixed constant `PodShell.Command`: bash when present, else sh. No user-chosen command |
| Container | Asked one, else the default-container annotation, else the first; pod must be Running and the container running |
| Exec failure | The status channel's message (e.g. no `/bin/sh`) is shown as the last output line; reason `exited` |
| Session ownership | The cluster session stays open with the shell (`ClusterApiCalls.RunKeepingSessionAsync`, `PodTerminalSession` adapts it to the terminal service) |
| Audit | `pod.exec` on open (container only). The hub has no `HttpContext`, so `HubActorFilter` gives `ICurrentActor` the connection's user |
| UI | A panel fixed to the bottom (one shell, container picker, close button), mounted in the cluster layout; reworked later |
| Permissions | Every signed-in user for now, like the server terminal |
