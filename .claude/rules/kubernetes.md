---
paths:
  - "backend/Src/TimeOps.Kubernetes/**"
  - "backend/Tests/TimeOps.Kubernetes.Tests/**"
  - "backend/Src/TimeOps.Application/Features/Apps/**"
  - "backend/Src/TimeOps.Application/Features/Clusters/**"
  - "backend/Src/TimeOps.Infra/Kubernetes/**"
  - "backend/Src/TimeOps.Infra/Services/Apps/**"
  - "backend/Src/TimeOps.Infra/Services/Clusters/**"
  - "backend/Src/TimeOps.Application/Features/Charts/**"
  - "backend/Src/TimeOps.Infra/Services/Charts/**"
  - "backend/Src/TimeOps.Infra/Charts/**"
  - "backend/Tests/TimeOps.IntegrationTests/FeatureTests/ChartTest/**"
---

# Kubernetes deploy engine rules

Design: `docs/superpowers/specs/2026-11-10-kubernetes-deploy-design.md`; reference: `docs/kubernetes.md`.

## Boundary

- `TimeOps.Kubernetes` references **no** TimeOps project (not Provisioning), no EF Core, no ASP.NET. Allowed:
  KubernetesClient, CliWrap, YamlDotNet, `Microsoft.Extensions.*.Abstractions`.
- The engine never persists anything. It reports through `IApplyReporter`; Infra decides where it goes (DB, SignalR).
- It gets a cluster as a kubeconfig (already decrypted / read) and an optional server URL override. How the API is
  reached (SSH tunnel through a k3s node) is Infra's job (`Infra/Kubernetes/SshTunnelClusterConnector`).

## Rendering

- Charts render with the helm **CLI** (`helm template`) through CliWrap: timeout + cancellation, no shell. Values go
  to a private temp file (0600), deleted afterwards; never on the command line, never logged. Its output is read up to
  `HelmOptions.MaxOutputBytes` (more stops helm and fails the render; stderr is kept to the error length), then parsed
  through `YamlLimits` like every YAML tree (SEC-57).
- Chart sources need a pinned version (no "latest").

## Apply

- Server-side apply only: `fieldManager: "timeops"`; plan = the same request with `dryRun=All` (never a write).
- Ownership: label `timeops.io/app=<app id>`, annotation `timeops.io/revision=<n>`. An existing object without the
  label is a conflict unless the application allows adoption.
- Prune and uninstall touch only the application's inventory; **never** a `Namespace` or a
  `CustomResourceDefinition`, nor an object with `helm.sh/resource-policy: keep`.
- Helm hooks follow Helm: install hooks on the first successful apply, upgrade hooks afterwards
  (`ApplyOptions.Upgrade`); hooks for other events (test, delete, rollback, unknown) are never applied as objects;
  hooks of a phase run by `hook-weight`; `hook-delete-policy` is honored (default `before-hook-creation`;
  `hook-succeeded` deletes only after every hook of the phase, in reverse; a hook with `resource-policy: keep` is never
  deleted, only applied over). Details: `docs/kubernetes.md` "Helm hooks".
- Existing data keys of an owned Secret keep the cluster's value unless `overwriteSecrets`.
- Logs, step messages, diffs and errors never contain values or Secret data (Secret diffs name keys only).
- Application YAML and Helm values are stored only as `ISecretProtector` ciphertext (purposes `app-yaml` /
  `app-values`, `AppSourceProtection`), on the application and on each run's snapshot (copied as ciphertext). They are
  decrypted in memory for the response and for the renderer; rendered manifests are never stored. Round trips are byte
  exact (no trim, no newline changes); limits are UTF-8 bytes (`Utf8Limit`).
- **Workspace secrets** (`Secrets/` in the engine, no persistence): `SecretPlaceholders` resolves
  `${{ secrets.NAME }}` on parsed YAML scalars only (values: any string; YAML: only `stringData` of `kind: Secret`;
  `$${{` escapes), `SecretNames` is the one UPPER_SNAKE_CASE normalization (mirrored by `frontend/src/lib/secret-name.ts`).
  Two passes per run: values are substituted **before** helm with `keepEscaped` (every `${{` left in them, from an
  escape or a secret's value, goes to helm as `$${{`); then the **rendered** manifests of every source are scanned
  (`ScanRendered`: names in a Secret's `stringData` or base64 `data` values; a valid reference anywhere else, keys
  included, fails the run) and substituted (`SubstituteManifests`, which also undoes the escapes). Names only the render
  shows (a chart's own values / templates) are resolved then, with the same group and scope checks; a successful apply
  records every name the render held (`rendered_secret_refs_json`, part of `App.SecretRefs()`).
  `ApplyOptions.StoreValues` makes a Secret holding a store value replace the cluster's value; chart-generated values
  keep the preservation rule. `RolloutStamp` writes `timeops.io/secrets-checksum` (hash only) on pod templates that read
  such a Secret; `LeakScanner` reports names, `ValueMask` masks values in every line, message and error. Values are
  resolved by `AppRunExecutionService` before connecting and never stored (runs record `secret_versions`: group +
  version per name). Which secret a name resolves to is decided only by `SecretResolution` (Application): the run
  snapshot's ordered variable groups, last group holding the name wins; the groups' scopes are checked again before
  resolving (docs/api/secrets.md "Variable groups").
- **Workspace variables** (`${{ vars.NAME }}`, not secret; docs/api/variables.md) go through the same tokenizer and the same
  two passes, a token carrying its kind: `vars.` never finds a secret. Allowed in any string value except the object's
  identity (`apiVersion`, `kind`, `metadata.name` / `namespace`); a value is literal text, never resolved again.
  A variable is ordinary text (`info`, a host), so "the key holds it" must never replace a whole key, unlike a secret:
  charts generate passwords next to it. `VariableMerge` changes only the variable's part of a live Secret key;
  `Manifest.VariableKeys` (keys TimeOps substituted itself) is exact, text matching is only for what went through helm.
  `RolloutStamp` writes them in a **separate** annotation, `timeops.io/variables-checksum` (ConfigMap and Secret keys the
  pod reads; a hash of the variables' values, never of the text around them): `secrets-checksum` must stay byte for byte the same, or every stamped workload restarts on upgrade.
- Kinds without a typed client go through `IClusterSession.Rest` (`KubeRest`: GET / apply / DELETE with the client's
  credentials) and `Discovery` (kind → resource; `Invalidate()` after CRDs are established).
- Application runs: execution in `Infra/Services/Apps/AppRunExecutionService` (Connect → Render → Plan → Apply →
  Wait for health → Prune; uninstall: Connect → Delete → Wait for deletion), run from the run's snapshot; locks: one
  active run per cluster plus the provisioning cross-check (`APP_SERVER_BUSY` / `RUN_CLUSTER_BUSY`).
- `ClusterConnector` opens **every** cluster directly from its stored kubeconfig (one path for all callers).
  **Server** clusters: `SshTunnelClusterConnector.ReadKubeconfigAsync` reads `k3s.yaml` over SSH (`K3sKubeconfig`,
  `sudo -n`, plain `sh` for root) only on create, on "Refresh credentials" and as a backfill when none is stored; it is
  inspected, encrypted (`Cluster.StoreServerKubeconfig`) and the API is reached at `https://<server host>:6443`
  (`ServerApiAddress`). The tunnel (`SshTunnelClusterConnector.OpenAsync`, `IRemoteShell.ForwardLocalAsync`) stays
  for later reuse and is not called by default. **Imported** clusters: the pasted kubeconfig is checked by
  `KubeconfigInspector` (embedded certificate or token only; no `exec`/`auth-provider`/file paths; loopback server needs
  an API address), stored only through `ISecretProtector` (purpose `kubeconfig`), decrypted per session, never returned,
  logged or quoted in an error (parse errors report the exception type only).
- Sessions are always built from the inspector's **minimal copy** (only the checked context, cluster and user;
  `BuildConfigFromConfigObject`), never from the raw file: KubernetesClient matches names case-insensitively and would
  otherwise pick an unchecked entry (e.g. an `exec` user). TLS with a kubeconfig CA checks the chain only, not the host name.

## Cluster resources (Kubernetes IDE style pages)

Spec: `docs/superpowers/specs/2026-11-11-cluster-resources-design.md`; API: `docs/api/cluster-resources.md`.

- Fixed kind catalog `Resources/ResourceKinds` (page slug → group/version/plural/namespaced + allowed actions); the Api
  accepts no other kind. Generic kinds / CRDs, watch, exec and port-forward come later.
- Reads: `KubeRest.ListAsync` pages with `limit`/`continue` up to `ResourceKinds.ListCap` items (`truncated` beyond);
  lists are filtered, sorted and paged in the browser (the Kubernetes API has no search or sort).
- Writes from the UI use field manager **`timeops-ui`** (`KubeRest.UiFieldManager`), never `timeops` (deploy), so the
  next deploy only takes back the fields its manifests set. Edit YAML = `PUT` with the request's `resourceVersion`
  (409 → `CLUSTER_RESOURCE_CONFLICT`); restart = pod-template annotation `kubectl.kubernetes.io/restartedAt`; scale = merge
  patch of `/scale`; delete with a `uid` sends `preconditions.uid` (`KubeRest.DeleteAsync(path, uid, ct)`), so a
  recreated object (409 → `CLUSTER_RESOURCE_RECREATED`) is never deleted by mistake. The UI always sends the uid.
- `ResourceSanitizer` runs on everything that leaves the engine: drops `managedFields` and the
  `kubectl.kubernetes.io/last-applied-configuration` annotation; for Secrets also `data` / `stringData` in lists and
  details (key names and sizes only, Helm release Secrets included). Secret values leave only through
  `ClusterSecretService` (`SecretData`: decoded, merge patch with `resourceVersion`) and the Secret's YAML (base64
  `data`, `revealSecretData`); every such read is audited **before** returning (`secret.reveal`), every change after it
  (`secret.update`, key names only), responses `Cache-Control: no-store`. ConfigMap values are not secret: the detail returns
  them, `ClusterConfigMapService` (`ConfigMapData`: `data` + `binaryData`, merge patch with `resourceVersion`) changes
  them per key, audited as `resource.update` with key names only. Node, Namespace, Event and ReplicaSet are
  read-only (`CLUSTER_RESOURCE_READ_ONLY`; ReplicaSet has no list page, it opens from an application's tree). A replace puts back the live object's last-applied annotation.
- Pod logs are passed through only: never logged or stored, capped (`tailLines` ≤ 5000, `limitBytes` 1 MiB).
- Pod shell (`Exec/`): the command is the constant `PodShell.Command`, never built from input; pod, container and
  namespace only travel in the URL. Input/output pass through (never logged or stored); opening is audited
  (`pod.exec`). Tests fake `IPodShellOpener` (integration) and use a loopback WebSocket pair (engine), since the exec
  WebSocket bypasses the stub `HttpClient` handlers.
- Objects labelled `timeops.io/app` carry their application id; the UI warns before edit, scale, restart and delete.

## Chart repositories (Charts page)

API: `docs/api/charts.md`.

- `Charts/` reads public Helm repositories over HTTP(S): `ChartIndex` (index.yaml → charts by name, versions newest
  first, `ChartVersions` SemVer order), `ChartPackage` (the chart's own `README.md` / `values.yaml` from the `.tgz`,
  streamed, 512 KiB each), `IChartRepositoryReader` / `HttpChartRepositoryReader` (size caps, timeout, conditional
  `If-None-Match`, at most `MaxConcurrentReads` at once; failures as `ChartRepositoryFailure`, messages name host and
  status only). URLs go through `ChartRepositoryUrls` (http(s), no user info, query or fragment). Every connection,
  redirects and archive hosts included, passes `HttpChartRepositoryReader.IsBlocked` (link-local / cloud metadata,
  multicast, unspecified refused; private and loopback allowed for self-hosted repositories). Archives are inflated at
  most `ChartPackage.MaxDecompressedBytes`. The engine caches nothing: `ChartService` (Infra) keeps reads in
  `IChartIndexCache` (`InMemoryChartIndexCache`, singleton).
- Integration tests replace `IChartRepositoryReader` with `FakeChartRepositoryReader` (`ChartApiFactory`); engine tests
  use a stub `HttpMessageHandler` and archives built in memory.

## Application tree

Spec: `docs/superpowers/specs/2026-11-12-application-resource-tree-design.md`.

- `Tree/ResourceTreeBuilder` reads an application's inventory live (GET per item) and its children, listed per
  namespace of the managed objects (only the child kinds whose owner kinds are present, capped by `ChildListCap`) and
  matched by `ownerReferences` uid. Read only, nothing cached or stored; nodes carry `ResourceSanitizer` output.
  The rules are one table (`Children`): a row "child kind ← owner kinds"; the owner `*` means any **custom kind**
  (`IsCustomKind`: group not core, apps, batch, policy, autoscaling or `*.k8s.io`), whose StatefulSets, Deployments, Pods, Services,
  PVCs, Secrets, ConfigMaps and Jobs are listed only in namespaces holding one (rows run in order: a workload row comes
  before the rows of its children). Add a row, never a kind-specific branch.
- `Tree/TreeHealthChecks` is the tree's health; it reuses `HealthChecks` but never changes it (that is what an apply
  waits for). Application health = worst **managed** node; children (pods) show their own health only.
  Operator kinds get their rule in the `CustomKinds` table by (group, kind) (today: CloudNativePG `Cluster`, ready
  instances vs `spec.instances`, degraded in a phase the operator cannot leave); other custom kinds are healthy once
  they exist.

## Tests

- Engine tests use a stub Kubernetes API (`DelegatingHandler`) and a fake helm script; no cluster, no network.
- Integration tests (`ClusterApiFactory`) run the real `ClusterConnector` / `SshTunnelClusterConnector` over
  `FakeSshConnector` (serves `k3s.yaml`; `KubeconfigReads` counts reads: once per create / backfill / refresh) and replace
  `IClusterSessionFactory` with direct sessions over the engine's `StubKubernetesApi` (linked source file; it also
  lists collections, replaces with resourceVersion checks and merges patches) and
  `IManifestRenderer` with `FakeManifestRenderer` (YAML renders for real; charts render a ConfigMap; hold / fail).
