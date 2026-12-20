# Applications API

An **application** (the usual GitOps term; C# `App`) is a Helm chart or plain YAML installed into one namespace of one
cluster. All routes are workspace-scoped and need a session (`docs/api/auth.md`). Design:
`docs/superpowers/specs/2026-11-10-kubernetes-deploy-design.md`; engine: `docs/kubernetes.md`. Types: `pnpm gen:api`.
Enums are snake_case strings. Runs (plan / apply / uninstall): see "Runs" below.

## Endpoints

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/applications?page=&pageSize=&clusterId=&search=&sortBy=&sortDesc=` | `PagedResponse<AppSummaryResponse>`. `page`/`pageSize` as servers, `clusterId` filter, `search` (≤ 200) matches name or namespace (case-insensitive), `sortBy` a field of `AppSummaryResponse` (`name` default, `namespace`, `createdAt`, `lastAppliedAt`, `revision`, …; no allowlist: an unknown field is a 500), `sortDesc` | 400 `VALIDATION_FAILED`, 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/applications/{id}` | `AppResponse` | 404 `APP_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/applications` | `CreateAppRequest` → `AppResponse` | 400 `VALIDATION_FAILED` / `APP_SECRET_UNKNOWN` (a referenced secret is in none of the attached groups; the message suggests the closest name of those groups) / `APP_VARIABLE_GROUP_UNKNOWN` / `APP_VARIABLE_GROUP_NOT_ALLOWED` (a group's scopes exclude the cluster + namespace) / `APP_SOURCE_REPOSITORY_UNKNOWN`, 404 `CLUSTER_NOT_FOUND`, 409 `APP_NAME_TAKEN` (same name in the cluster namespace) |
| PUT | `/api/v1/workspaces/{ws}/applications/{id}` | `UpdateAppRequest` → `AppResponse`. Changes apply on the next run (a queued run uses its own snapshot) | 400 `VALIDATION_FAILED` / `APP_SECRET_UNKNOWN` / `APP_VARIABLE_GROUP_UNKNOWN` / `APP_VARIABLE_GROUP_NOT_ALLOWED` / `APP_SOURCE_REPOSITORY_UNKNOWN`, 404 `APP_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/applications/{id}/resources` | `AppResourceTreeResponse`: the application's objects read live (its inventory) with their children (Deployment → ReplicaSet → Pod; StatefulSet / DaemonSet / Job → Pod; CronJob → Job → Pod; Service → EndpointSlice) and the health of each; nothing stored, polled by the page. Nothing deployed → `health: missing`, no nodes, no cluster call. Spec: `docs/superpowers/specs/2026-11-12-application-resource-tree-design.md` | 404 `APP_NOT_FOUND` / `CLUSTER_NOT_FOUND`, 403 `CLUSTER_RESOURCE_FORBIDDEN`, 502 `CLUSTER_UNREACHABLE` / `CLUSTER_KUBECONFIG_UNREADABLE` |
| DELETE | `/api/v1/workspaces/{ws}/applications/{id}?forget=` | 204. Allowed when nothing is deployed (never applied, or uninstalled). With objects in the cluster only with `forget=true`: removes it from TimeOps **without touching the cluster** (the UI confirms). Run history stays | 404 `APP_NOT_FOUND`, 409 `APP_NOT_UNINSTALLED` / `APP_RUN_ACTIVE` (a run is queued or running: wait or cancel it) |

Health: the list does not carry it; the page reads `GET …/app-health?kind=cluster_application&appIds=…`
(`docs/api/app-health.md`). Every `GET …/applications/{id}/resources` records the application's health there.

## Bodies

- **Secret references** (`docs/api/secrets.md`): `${{ secrets.NAME }}` (inner spaces ignored, `$${{` = literal `${{`).
  Helm/OCI: in any string value of `valuesYaml` (not keys). YAML: only in `stringData` values of `kind: Secret` objects;
  anywhere else (Deployment `env.value`, ConfigMap, annotations, Secret `data`) is a 400 `VALIDATION_FAILED` on `yaml`.
  Wrong spellings (`${{ NAME }}`, `${{ secret.NAME }}`, non-canonical names) are a 400 with the canonical form.
  Values are resolved at execution, never stored in the application or its runs.
- **Variable references** (`docs/api/variables.md`): `${{ vars.NAME }}` in any string value, outside Secrets too; not in a
  key or an object's `apiVersion`, `kind`, `metadata.name`, `metadata.namespace`.
- **References inside a chart** (its own `values.yaml` or templates): found only when a run renders the chart, so
  saving does not check them. After rendering (every source), a reference in a Secret's `stringData` or base64 `data`
  (`b64enc`) resolves from the attached groups like the values' (groups and scopes checked again). A name none of them
  holds, or a valid reference **outside** a Secret's values (another object, a key, the Secret's metadata), fails the
  run before Plan ("Nothing was applied"). Malformed references (`${{ github.sha }}`) stay text. `$${{` in
  `valuesYaml` and a `${{` inside a secret's value reach the cluster as text: the second pass never resolves them.
  They are handed to helm as `$${{` and turned back after rendering, so a template that transforms such a value
  (`sha256sum`, `trunc`, `b64enc` outside Secret `data`) sees the escaped text.
- **Managed Secret**: `managedSecretKeys` (canonical names) makes TimeOps render a `kind: Secret` named
  `managedSecretName` (default `<app>-secrets`) in the application's namespace, keys = names; charts read it with their
  `existingSecret`-style values, YAML workloads with `secretKeyRef` / `envFrom`.

- `CreateAppRequest { clusterId, name, namespace, sourceType, repoUrl, chart, version, valuesYaml, yaml, adoptExisting, overwriteSecrets, timeoutSeconds, managedSecretName?, managedSecretKeys?, variableGroupIds?, git?, environmentId? }`
  - `environmentId` (`docs/api/environments.md`): the stage it belongs to; null = none. Also on
    `UpdateAppRequest`, where it is replaced like every field (null = none). Checked on every save: 404
    `ENVIRONMENT_NOT_FOUND` (missing or another workspace), 400 `ENVIRONMENT_NOT_ALLOWED` (an `only` rule matching the
    cluster + namespace refuses it, or refuses "none"). Responses carry `environment { id, name, color, protected }`
    (list rows too); the list filters with `?environmentId=`.
  - `name` (≤ 53) and `namespace` (≤ 63): DNS labels (lowercase letters, digits, `-`). They never change.
  - `sourceType`:
    - `helm_repo`: `repoUrl` (`https://…`, ≤ 500), `chart` (≤ 200), `version` (≤ 100) required.
    - `oci`: `repoUrl` (`oci://…`) and `version` required; `chart` optional.
    - `yaml`: `yaml` (≤ 64000 **UTF-8 bytes**) required; must parse into at least one object (`apiVersion`, `kind`, `metadata.name`).
    - `git`: `git { repositoryId, path?, revision?, valueFiles? }` required (and refused for the other types):
      a connected repository (`docs/api/source-repositories.md`), the directory holding `Chart.yaml` or YAML manifests
      (empty = root; relative, no `.` / `..`), a branch, tag, `refs/…` or full SHA (empty = `HEAD`), and value files
      relative to the path (≤ 20, Helm only, applied in order before `valuesYaml`). Every run fetches the revision
      ("Fetch source" step) and records `commitSha` / `commitRef` / `commitSubject`; `fromRunId` redeploys that commit.
      A path with `kustomization.yaml` fails the run (not supported yet); chart dependencies must be vendored in
      `charts/`. 400 `APP_SOURCE_REPOSITORY_UNKNOWN` when the repository is not connected in the workspace.
    - Chart versions are pinned: `latest` is rejected.
  - `valuesYaml` (≤ 64000 UTF-8 bytes): empty or one YAML mapping. Shown, **never logged**.
  - `yaml` and `valuesYaml` are **stored encrypted** (`ISecretProtector`, purposes `app-yaml` / `app-values`), also in
    each run's snapshot, and returned byte for byte (no trimming or newline changes). They may hold Secret data;
    prefer a Secret created in the cluster or an external secret store (Key Vault guide: next step). Text with an
    unpaired UTF-16 surrogate is a 400. Empty or whitespace-only `valuesYaml` is stored as none (null).
  - The key ring sits in the same database for now (`docs/database.md`): encryption keeps the values out of column
    dumps, logs and partial exports, not out of a full copy of the database.
  - `adoptExisting`: take over existing objects no application manages (otherwise they are conflicts). Objects
    labelled for another application are conflicts either way; an apply stopped by conflicts fails with a message that
    counts unowned objects, objects of existing applications (named) and objects of applications missing from the
    workspace, each with its remedy.
  - `overwriteSecrets`: apply rendered Secret data as is (otherwise existing keys keep the cluster's value).
  - `timeoutSeconds`: health wait, 30–3600 (default 300).
- `variableGroupIds` (optional, on create and update): the variable groups to attach (secrets and variables), in resolution order (1–20, no
  repeat; the **last** group holding a name wins). Create without it = `[default group]` (its id is the workspace id);
  update without it keeps the current groups.
- `UpdateAppRequest`: the same without `clusterId`, `name`, `namespace`.
- `AppResponse { id, clusterId, clusterName, name, namespace, sourceType, repoUrl, chart, version, valuesYaml, yaml, adoptExisting, overwriteSecrets, timeoutSeconds, revision, inventoryCount, lastRunId, lastAppliedAt, createdAt, updatedAt, sourceUnreadable, git? }`; `git { repositoryId, repositoryName, repositoryUrl, path, revision, valueFiles }` (name / URL null when the repository was deleted). `AppRunResponse` adds `commitSha`, `commitRef`, `commitSubject`, `sourcePath`, `sourceRevision` for Git runs.
  `secretRefs`: workspace secret names the source and the managed Secret reference, plus those only the last
  successful apply found in the rendered chart (they count for "in use", "save and apply" and `secretsChanged`);
  `managedSecretName` /
  `managedSecretKeys`: the managed Secret; `secretsChanged`: a referenced name now resolves to another secret or
  version (new value, or groups attached / removed / reordered) or the references changed, since the last successful
  apply. `variableRefs` / `variablesChanged`: the same for variables (compared by group and value).
  `variableGroups: [{ id, name }]`: attached groups in resolution order. `sourceChanged`: something is deployed (not after an uninstall), and the source
  (type, repository, chart, version, YAML, values: compared decrypted), the managed Secret or the variable groups (order
  included) differ from the last successful apply; changes made in the cluster are not detected (Plan finds them).
  `sourceUnreadable`: the stored YAML / values do not decrypt (the encryption keys of the installation changed); both are
  then null. The application stays usable: paste the source again (PUT), or uninstall / delete it. A run of such a
  source fails with a message saying so.
  `revision` increments on each successful apply; `inventoryCount` = objects TimeOps owns in the cluster.
- `AppSummaryResponse`: the list row (no values or YAML).
- `AppResourceTreeResponse { health, nodes, truncated }` (`GET .../resources`):
  - `health` (`AppHealth`, best to worst): `healthy`, `suspended` (paused Deployment, suspended CronJob), `progressing`,
    `unknown` (the cluster no longer serves the kind), `missing` (in the inventory, not in the cluster; for the
    application: nothing deployed), `degraded` (crash loop, image pull failure, failed Job, progress deadline exceeded).
    The application's health is the worst of its **managed** nodes; children show their own.
  - `truncated`: a namespace had more than 2000 objects of a child kind; some children may be missing.
  - `AppResourceNodeResponse { uid, apiVersion, kind, namespace, name, parentUids, managed, resourceKind, health,
    healthMessage, createdAt, ready, status, restarts, revision, images, serviceType, ports }`:
    - `uid` null for a missing node or an unknown kind; `parentUids` empty for the application's own objects; `managed`
      true for those (inventory), false for children (ReplicaSet, Pod, Job, EndpointSlice).
    - `resourceKind`: the cluster page slug (`deployments`, `pods`, `replicasets`, …) used to open the object's sheet;
      null when the cluster pages do not show that kind (EndpointSlice, CronJob, custom kinds).
    - Display fields, null / empty when not relevant: `ready` (Pod containers, workload replicas: `1/1`), `status` (Pod,
      like `kubectl get pods`), `restarts` (Pod), `revision` (Deployment, ReplicaSet), `images` (Pod and workloads),
      `serviceType` and `ports` (Service: `80/TCP`, `80:30080/TCP`). No Secret or ConfigMap data, no env values.

## Runs

| Method | Route | Body → success | Errors |
|---|---|---|---|
| POST | `/api/v1/workspaces/{ws}/applications/{id}/runs` | `StartAppRunRequest { mode: plan \| apply \| uninstall, fromRunId?, confirmEnvironment? }` (`confirmEnvironment`: the environment's name, ignoring case, for apply / uninstall in a protected environment; otherwise 400 `ENVIRONMENT_CONFIRMATION_REQUIRED`) → `AppRunResponse` (queued). The run stores a **snapshot** of the source (or of `fromRunId`'s: "run again" / rollback) and executes it | 400 `VALIDATION_FAILED` / `APP_NOTHING_TO_UNINSTALL` / `APP_RUN_OTHER_APPLICATION`, 404 `APP_NOT_FOUND` / `APP_RUN_NOT_FOUND`, 409 `APP_CLUSTER_BUSY` (one active application run per cluster; names it) / `APP_SERVER_BUSY` (a provisioning run is active on a node) |
| GET | `/api/v1/workspaces/{ws}/application-runs?page=&pageSize=&appId=&status=&mode=&search=&sortBy=&sortDesc=` | `PagedResponse<AppRunResponse>`, newest first | 400 `VALIDATION_FAILED`, 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/application-runs/{runId}` | `AppRunDetailResponse { run, steps, objects, objectsTruncated, snapshot, warnings, secretVersions }` (snapshot decrypted, with `managedSecretName` / `managedSecretKeys`; `snapshot.sourceUnreadable` as for the application; `warnings`: e.g. "Secret X appears in ConfigMap/y", names only; `secretVersions`: workspace secret name → version the run used; `variableGroups`: name → the group it came from) | 404 `APP_RUN_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/application-runs/{runId}/logs?afterSeq=` | `RunLogLine[]` (stored lines) | 404 `APP_RUN_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/application-runs/{runId}/cancel` | `AppRunResponse` | 404 `APP_RUN_NOT_FOUND`, 409 `APP_RUN_NOT_CANCELLABLE` |

- An apply whose plan step finds a **conflict** fails before writing anything (the run's objects show the conflicts).
  A render with more objects than the inventory can track fails before writing anything too.
- Steps (`RunStepResponse`, as provisioning): plan = Connect, Render, Plan; apply = Connect, Render, Plan, Apply, Wait for
  health, Prune; uninstall = Connect, Delete, Wait for deletion.
- `objects[]`: `{ key, group, kind, namespace, name, action, changedPaths, message }`, `action` `create` | `update` |
  `unchanged` | `conflict` | `prune` | `kept` | `delete`. `changedPaths` are field paths (`spec.template.spec.containers[0].image`);
  for Secrets only key names (`data.password`). **Never values.** `kept` = never deleted (namespaces, CRDs) or managed
  by another application; for Secrets `message` lists keys kept from the cluster.
- Counts on `AppRunResponse`: `countCreated/Updated/Unchanged/Conflict/Pruned/Failed`; `revision` = the revision a
  successful apply wrote.
- Live logs: SignalR `/hubs/runs`. Load the run and `logs` over REST, then `SubscribeApp(workspaceId, runId, lastSeq)`
  (returns buffered lines after it); events `RunLog (runId, RunLogLine)`, `RunStep (runId, RunStepResponse)` and
  `AppRunStatus (runId, AppRunResponse)`.
