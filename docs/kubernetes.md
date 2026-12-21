# Kubernetes deploy (applications)

How TimeOps deploys Helm charts and plain YAML to clusters. Design and decisions:
`docs/superpowers/specs/2026-11-10-kubernetes-deploy-design.md`. API: `docs/api/clusters.md`,
`docs/api/applications.md`. Where the engine sits: [architecture](developer-guide/architecture.md).

## Terminology

| Term | Meaning |
|---|---|
| **Cluster** | A Kubernetes cluster built from TimeOps servers (`clusters` + `cluster_nodes`). v1: single-node k3s created from one ready server |
| **Application** (the usual GitOps term; C# `App`) | What runs on a cluster: cluster + namespace + chart (or plain YAML) + values |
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

**Imported (`kubeconfig`)**: the user pastes a kubeconfig (as in desktop Kubernetes tools, e.g. `sudo cat /etc/rancher/k3s/k3s.yaml`).
`KubeconfigInspector` checks it before it is stored: the context exists, the user authenticates with embedded data
(client certificate or token; `exec`/`auth-provider` plugins and file paths are refused), and a loopback server needs
an API address. Stored through `ISecretProtector` (purpose `kubeconfig`), decrypted per session, never returned or
logged. Reached directly; TLS verified against the kubeconfig's CA chain (KubernetesClient skips the host-name check when a CA is given; a
failed verification gets a hint: wrong CA, or `--tls-san` when no CA is given).
Node count comes from the API. No TimeOps nodes, so the provisioning cross-check does not apply.

**From a server (`server`)**: reached **directly** like an imported cluster, at `https://<node host>:6443` (IPv6 in
brackets), with the node's k3s kubeconfig stored encrypted (`ISecretProtector`, purpose `kubeconfig`). The kubeconfig
is read over SSH only on create, on **Refresh credentials** (`POST /clusters/{id}/refresh-credentials`) and as a
**backfill** when a cluster created before 2026-11-11 is first opened (`ClusterConnector`,
`SshTunnelClusterConnector.ReadKubeconfigAsync`):

1. SSH to the cluster's first `server` node with its **pinned host key** and stored credential.
2. `sudo -n cat /etc/rancher/k3s/k3s.yaml` (fixed script; needs passwordless sudo for the SSH user; `root` reads it
   without sudo). Any failure to connect, read or parse it is a 502 (`CLUSTER_UNREACHABLE` /
   `CLUSTER_KUBECONFIG_UNREADABLE`), never a 500.
3. `KubeconfigInspector` checks it, it is encrypted on the cluster (`Cluster.StoreServerKubeconfig`) and the SSH
   connection closes. Every later session is a direct HTTPS connection: no SSH per check, run or page refresh. When
   the node's host is edited, the next session follows it (`Cluster.MoveServerApi`; the kubeconfig stays).

TLS: the k3s certificate does not list the node's public address, but the kubeconfig carries the cluster CA and the
chain is checked against it, so no `--tls-san` is needed. Port 6443 must be reachable from TimeOps (the k3s profile
opens it in ufw); a failure says so and suggests Refresh credentials (k3s reinstalled, certificates rotated). The SSH
tunnel (`SshTunnelClusterConnector.OpenAsync`: local forward to the node's `127.0.0.1:6443`) stays in the code for
clusters whose API port is closed, later; it is not called.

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
  `adoptExisting`. An object labelled for another application is always a conflict (`ObjectResult.ConflictOwner`
  names it). An apply run plans first and **writes nothing** when the plan found a conflict; its error
  (`AppConflictMessages`) counts each kind with its remedy: unowned → adopt; owned by an existing application → named,
  uninstall / forget it; owned by an application missing from the workspace → remove the `timeops.io/app` label then
  adopt (never delete a CRD that still has resources).
- **Diff**: changed field paths between the live object and the dry-run result (`spec.replicas`,
  `spec.template.spec.containers[0].image`), ignoring server-set metadata, `status` and the revision annotation.
  **Never values**; for Secrets only key names (`data.password`).
- **Generated secrets**: charts that generate random values render new Secret data on every render. For a Secret
  TimeOps owns that exists, existing data keys **keep the cluster's value**; new keys are added (the object result says
  "kept from the cluster: …"). `overwriteSecrets` applies rendered values as they are. `stringData` is folded into
  `data` first.
- **Helm hooks** (`HelmHooks`, `HookPhase` flags: one object can name several events). An object with `helm.sh/hook`
  is a hook, never a normal object, and is not part of the inventory. Install and upgrade are told apart as Helm does:
  an apply is an **upgrade** once an apply of the application succeeded and its inventory is not empty
  (`ApplyOptions.Upgrade`; a failed first apply is retried as an install, an uninstall starts over). An install runs
  `pre-install` hooks before the main objects (each waited for) and `post-install` hooks after they are healthy; an
  upgrade runs `pre-upgrade` / `post-upgrade` instead. Within a phase hooks run by `helm.sh/hook-weight` (ascending,
  ties in kind order), each waited for before the next. Hooks for other events are never applied: `test*`,
  `pre-delete` / `post-delete` (uninstall does not run them yet), rollback and unknown values. The run log names the
  mode ("Chart hooks: install / upgrade").
- **`helm.sh/hook-delete-policy`**: `before-hook-creation` (Helm's default when the annotation is missing, any kind):
  the earlier run's object is deleted before the hook is created again; `hook-failed`: only the hook that failed is
  deleted, and the phase stops; `hook-succeeded`: deleted once **every** hook of the phase succeeded, in reverse order
  (as Helm: a hook Job's ServiceAccount and RBAC, hooks themselves, must outlive the Job). A hook `Namespace` or CRD is never deleted. Consequences: a hook Secret or
  ConfigMap is created afresh on every run (cluster values are not preserved, as with Helm); a hook naming the pre
  and post event of the same mode runs in both phases (created, deleted, created again).
- Earlier TimeOps versions deleted each `hook-succeeded` hook as soon as it was ready, so a hook Job lost its
  ServiceAccount before its pod started (`serviceaccount … not found`, the Job never ran), and ignored the weight.
- Earlier TimeOps versions applied hooks of other events as normal objects (a `pre-delete` cleanup job ran on every
  apply, an unknown hook such as `crd-install` was applied and tracked); they are now skipped. A chart made only of
  hooks keeps an empty inventory, so every apply of it is an install.
- **`helm.sh/resource-policy: keep`**: prune and uninstall keep the object (reported `Kept`, plan included). A kept hook is
  never deleted either (no `before-hook-creation`, no `hook-succeeded` / `hook-failed`): it is applied over. Such hooks
  often carry a finalizer that blocks deletion (OpenEverest's default `PodSchedulingPolicy` objects), and a failed first
  apply is retried as an install, which runs `post-install` hooks again.
- Templates are still rendered as an install (`helm template` without `--is-upgrade`): `.Release.IsInstall` is always
  true.
- **Health**: Deployment (observed generation current, updated = available = desired), StatefulSet (ready = desired,
  current revision = update revision), DaemonSet (ready = desired), Job (succeeded ≥ 1; failed = degraded), PVC (Bound),
  CRD (Established); other kinds are healthy once applied. Progress is logged when it changes ("1/3 ready").
- **Errors**: immutable-field and validation errors fail the run with the API server's message (Secrets: the reason
  only, the message can quote data). For other kinds the server's message is kept because it is needed to fix the
  manifest; it can quote a field value (e.g. an env value from the chart's values), one more reason values must not
  hold secrets. No automatic delete/recreate.
- **Aborts**: a cancel, a lost connection or a client timeout after the first write still records inventory = previous ∪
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
| plan | Connect, (Fetch source), Render, Plan |
| apply | Connect, (Fetch source), Render, Plan, Apply, Wait for health, Prune |
| uninstall | Connect, Delete, Wait for deletion |

**Fetch source** runs for Git sources only (`docs/superpowers/specs/2026-11-13-deploy-from-git-design.md`): resolve the
revision to a commit, check out the path through `TimeOps.Sources` (owner `app-run` + run id, deleted when the run
ends), read it (`Infra/Services/Apps/GitSourceLayout`: `Chart.yaml` → local chart rendered with its value files then
the application's values; otherwise the directory's `*.yaml` / `*.yml`; Kustomize and non-vendored chart dependencies
refused), and record `commit_sha` / `commit_ref` / `commit_subject` on the run. "Run again" pins the recorded commit.

- Same rules as provisioning runs ([conventions](developer-guide/conventions.md#runs-and-background-work)): the table is the source of truth, owner + lease,
  interrupted on lease expiry, never re-run automatically. Worker: `AppRunWorker` (Api). `Provisioning:MaxConcurrentRuns`
  applies to each worker separately: up to that many provisioning runs **and** that many application runs at once.
- **Locks**: one active application run per **cluster** (unique filtered index); a second start → 409
  `APP_CLUSTER_BUSY`. An application run is refused while a provisioning run is active on a cluster node
  (`APP_SERVER_BUSY`), and a provisioning run is refused on a node of a cluster with an active application run
  (`RUN_CLUSTER_BUSY`) — a best-effort check across two tables.
- Logs: chunked like provisioning, live over `/hubs/runs` (`SubscribeApp`). Lines, step messages and object results
  never contain values or Secret data (workspace secret values are masked, see below).

## Workspace secrets in runs

API and UI: `docs/api/secrets.md`; design: `docs/superpowers/specs/2026-11-11-workspace-secrets-design.md`.

- **Resolve before connecting**: a run (plan or apply; not uninstall) collects the `${{ secrets.NAME }}` references of
  its **snapshot** (values, YAML `stringData`, managed Secret keys) and reads the **current** value and version of each
  from `workspace_secrets`. A deleted secret fails the run "Secret `X` no longer exists. Nothing was applied." before
  the cluster is touched; a value that no longer decrypts fails it the same way. Values stay in memory; the run
  records only `secret_versions` (name → version, shown on the run).
- **Substitute**: Helm / OCI values are substituted before `helm template` (string scalars, written double-quoted);
  YAML sources after parsing, only in `stringData` of `kind: Secret`. `$${{` reaches the chart or the object as a
  literal `${{`. Saving is strict (wrong spellings, keys, other places are refused); a run is lenient: what saving would
  refuse stays as written and is never substituted, so a source saved before secrets existed (e.g. a CI config with
  `${{ github.sha }}`) keeps deploying.
- **Managed Secret**: with `managedSecretKeys`, TimeOps adds `kind: Secret` `<managedSecretName>` (`type: Opaque`,
  `metadata.namespace` = the application's namespace, `stringData` key = name → value) to the render; it is inventoried, pruned and uninstalled like any rendered object.
  A render that already contains a Secret with that name fails the run.
- **Store values win**: a Secret key whose rendered value holds a store value is applied with that value even when the
  cluster has another one (`ApplyOptions.StoreValues`); chart-generated random keys keep "Generated secrets" above.
  "Holds" = the whole value equals a store value (any length), or contains one of 4 characters or more.
- **Rollout**: workloads whose pod template reads such a Secret (env `secretKeyRef`, `envFrom`, secret volumes)
  get `timeops.io/secrets-checksum` on the pod template (`RolloutStamp`, a SHA-256 of names, keys and values of the
  keys holding store values only — a chart's random keys never change it): a changed value rolls the pods, an
  unchanged one does not. Objects without `metadata.namespace` count as the application's namespace on both sides.
  Jobs are not stamped (immutable pod template). The checksum is unsalted, like Helm's: who can read the Deployment
  can test guesses of a short value offline — use long random values.
- **Leaks**: a store value found outside Secret data (an env value, a ConfigMap, an annotation…) is a run **warning**
  ("Secret X appears in ConfigMap/y: anyone who can read that object sees it."), not a failure; warnings are stored
  on the run (`warnings`) and logged.
- **Masking**: log lines, step messages, object messages, the run error and the Api log of an unexpected run failure
  replace store values with `****` (`ValueMask`): the value as written, its escaped forms (JSON / Go `%q`: `\"`, `\\`,
  `\n`, `\r`, `\t`; the API server's `\u003c` `\u003e` `\u0026`) and each line of a multi-line value (a key printed
  over several log lines). helm's error output is masked before it is shortened (`RenderRequest.SensitiveValues`).
  Forms shorter than 4 characters are not masked (too common to match safely). Values containing `"` or `\` work
  everywhere: they are stored and delivered byte for byte.
- **Changed values**: an application whose last successful apply used another version of a referenced secret
  shows `secretsChanged`; the next apply (or "Save and apply" on the Secrets page) delivers the new value.

## Cluster resources

The cluster pages (API: `docs/api/cluster-resources.md`, spec:
`docs/superpowers/specs/2026-11-11-cluster-resources-design.md`). Engine part in `TimeOps.Kubernetes/Resources/`:

- `ResourceKinds`: the fixed catalog (page slug → apiVersion, kind, plural, scope, allowed actions). Built-in kinds
  only, so no discovery round trip; generic kinds and CRDs come later.
- `KubeRest.ListAsync` (pages of 500 with `continue`, capped at 2000), `ReplaceAsync` (`PUT`, conditional on
  `resourceVersion`), `PatchAsync` (merge / strategic merge), `GetTextAsync` (logs). Writes use field manager
  **`timeops-ui`**, never `timeops`, so a deploy only takes back the fields its manifests set.
- `ResourceSanitizer`: everything that leaves the engine loses `managedFields` and the last-applied annotation; Secrets
  lose every value (`"(hidden, N bytes)"`, key names and sizes kept), Helm release Secrets included.
- `ResourceEdit` (edited YAML → replace body: one document, same kind / name / namespace, the live last-applied
  annotation and status kept), `WorkloadPatches` (restart annotation `kubectl.kubernetes.io/restartedAt`, `/scale`),
  `PodLogs` (tail ≤ 5000 lines, 1 MiB; passed through, never logged or stored), `ResourceMetrics` + `Quantities`
  (metrics-server usage; optional), `YamlWriter` (JSON → YAML that reads back with the same types).

Summaries (`Application/Features/ClusterResources/ResourceSummaries`) map sanitized objects to one contract per kind;
services in `Infra/Services/ClusterResources/` open one session per request (`ClusterApiCalls`). The UI polls every
5 s while Live is on; watch and port-forward come later.

**Pod shell (exec):** `Exec/` in the engine. `PodShell.SelectContainer` (running pod, regular container, default-container
annotation), `PodShell.Command` (fixed: bash, else sh), `IPodShellOpener` → `WebSocketPodShellOpener` /
`WebSocketPodShell` (KubernetesClient `WebSocketNamespacedPodExecAsync` + `StreamDemuxer`: stdin, stdout, status,
resize; tty, no stderr). The WebSocket gets the session's CA, client certificate and token from the library, not from
the `HttpClient` handlers. Infra's `TerminalService.OpenPodAsync` keeps the cluster session open with the shell
(`ClusterApiCalls.RunKeepingSessionAsync`, `PodTerminalSession`) and drives it like an SSH terminal.

## Delete rules

- Application: delete when nothing is deployed (never applied, or uninstalled); otherwise only **forget**
  (`?forget=true`): removed from TimeOps, the cluster is not touched. Run history stays.
- Cluster: refused while it has applications (`CLUSTER_HAS_APPLICATIONS`). Nothing on the server changes.
- Server: refused while it is a node of a cluster (`SERVER_IN_CLUSTER`).

## Domains (later)

Applications on clusters get domains through the cluster's ingress controller (Ingress / HTTPRoute, cert-manager), not
the Docker proxy: plan in `docs/proxy.md` "Kubernetes clusters (later)".

## Requirements and limits

- The Api host needs the **helm CLI** (`Kubernetes:HelmPath`, default `helm` on PATH; `Kubernetes:TimeoutSeconds`,
  default 120, 5–900; `Kubernetes:MaxOutputBytes`, default 64 MiB, 1 MiB–1 GiB: a larger render stops helm and fails
  the step). Missing helm → the render step fails with a clear message; TimeOps never downloads it. Plain
  YAML applications need no helm. Git sources also need the **git CLI** (`Sources:GitPath`). The
  container image ships both: helm pinned and checksum-checked at build time (`HELM_VERSION` in
  `deploy/docker/Dockerfile`, `docs/releases.md`), git from the base image's packages.
- Chart sources need a pinned version (`latest` is rejected). OCI charts: `repoUrl` is the `oci://` reference
  (plus `chart` when given). Private repositories / registries need credentials: not supported yet.
- Values and YAML are stored encrypted and shown to users of the workspace; put passwords in workspace secrets
  (`${{ secrets.NAME }}`), not in the source.
- Bounds: values and YAML 64,000 characters; inventory 256,000; object results per run 256,000 (trimmed, flagged).

## Next

Cluster resources: watch (realtime), port-forward, generic kinds and CRDs, permissions per role.
An SSH tunnel for clusters whose API port is closed (the connector is kept), Kustomize from Git, an external secret store (Key Vault / External Secrets Operator), multi-node clusters, and releases.
