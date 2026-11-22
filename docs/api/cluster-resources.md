# Cluster resources API

Kubernetes objects of a cluster for the Lens-style cluster pages: whole lists of a fixed set of kinds, the YAML of an
object, edit, delete, restart, scale and pod logs. Every request opens a direct API session with the cluster's stored
kubeconfig (`docs/api/clusters.md` "Connection"); nothing is stored. Design:
`docs/superpowers/specs/2026-11-11-cluster-resources-design.md`; engine: `docs/kubernetes.md` "Cluster resources".
Types: `pnpm gen:api` (`PodSummary`, `ResourceListResponseOfPodSummary`, …).

Base route: `/api/v1/workspaces/{ws}/clusters/{clusterId}/resources`. `?namespace=` narrows a list to one namespace
and is **required** on object routes of namespaced kinds (ignored for `nodes`, `namespaces`).

## Kinds

| Slug (`{kind}`) | Kind | Actions besides list and YAML |
|---|---|---|
| `nodes` | Node | none (read-only) |
| `namespaces` | Namespace | none (read-only: never deleted from TimeOps) |
| `events` | Event | none (read-only) |
| `deployments` | Deployment | edit, delete, restart, scale |
| `pods` | Pod | edit, delete, logs |
| `statefulsets` | StatefulSet | edit, delete, restart, scale |
| `daemonsets` | DaemonSet | edit, delete, restart |
| `jobs` | Job | edit, delete |
| `services` | Service | edit, delete |
| `ingresses` | Ingress (`networking.k8s.io/v1`) | edit, delete |
| `configmaps` | ConfigMap | edit, delete; detail sheet with values, edited per key (see "ConfigMap values") |
| `secrets` | Secret | edit, delete; detail sheet with values on request (see "Secret values") |
| `pvcs` | PersistentVolumeClaim | edit, delete |
| `replicasets` | ReplicaSet | none (read-only; detail and YAML only, opened from an application's tree; no list page) |

## Endpoints

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/{slug}?namespace=` (one route per slug above) | `ResourceListResponse<XxxSummary> { items, truncated, metricsAvailable }`: every object of the kind (one namespace or all), read in pages of 500 up to **2000** (`truncated` beyond). Not sorted or paged: the page does it | 404 `CLUSTER_NOT_FOUND`, 403 `CLUSTER_RESOURCE_FORBIDDEN` (the cluster's RBAC refused), 502 `CLUSTER_UNREACHABLE` / `CLUSTER_KUBECONFIG_UNREADABLE` |
| GET | `/{kind}/{name}/detail?namespace=` | `ResourceDetailResponse { meta, resourceVersion, labels, annotations, ownerKind, ownerName, appName, events[], secret?, configMap? }`. `events`: the object's own events (`involvedObject.uid`), newest first, ≤ 100. `secret` (Secrets only): `{ type, keys[] { name, bytes }, storeKeys[] { key, secretName } }`, **no values** | 404 `CLUSTER_RESOURCE_KIND_UNKNOWN` / `CLUSTER_RESOURCE_NOT_FOUND`, 400 `CLUSTER_RESOURCE_NAMESPACE_REQUIRED`, + list errors |
| GET | `/secrets/{name}/data?namespace=` | `SecretDataResponse { resourceVersion, values[] { name, value, bytes, binary } }`: every value decoded (UTF-8; `binary` values have `value: null`). `Cache-Control: no-store`. **Audited** (`secret.reveal`, key names only) before it is returned | 404, 400, + list errors |
| PATCH | `/secrets/{name}/data?namespace=` | `UpdateSecretDataRequest { resourceVersion, set?: { key: text }, remove?: [key] }` → `SecretDataResponse` (new values and version). Merge patch with `metadata.resourceVersion`, field manager `timeops-ui`. **Audited** (`secret.update`, keys set / removed) | 400 `VALIDATION_FAILED` (key names `[-._a-zA-Z0-9]`, ≤ 253; at least one change; a key not both set and removed; ≤ 1 MiB), 404, **409 `CLUSTER_RESOURCE_CONFLICT`**, + list errors |
| PATCH | `/configmaps/{name}/data?namespace=` | `UpdateConfigMapDataRequest { resourceVersion, set?: { key: text }, remove?: [key] }` → `ConfigMapDataResponse { resourceVersion, values[] }`. Merge patch with `metadata.resourceVersion`, field manager `timeops-ui`; a removed key leaves `data` or `binaryData`, a set key that was binary becomes text. **Audited** (`resource.update`, `via: sheet`, keys set / removed, never values) | 400 `VALIDATION_FAILED` (same rules as Secrets), 400 `CLUSTER_RESOURCE_NAMESPACE_REQUIRED`, 404, **409 `CLUSTER_RESOURCE_CONFLICT`**, + list errors |
| GET | `/{kind}/{name}/yaml?namespace=` | `ResourceYamlResponse { yaml, resourceVersion, readOnly, appId, appName }` | 404 `CLUSTER_RESOURCE_KIND_UNKNOWN` / `CLUSTER_RESOURCE_NOT_FOUND`, 400 `CLUSTER_RESOURCE_NAMESPACE_REQUIRED`, + list errors |
| PUT | `/{kind}/{name}?namespace=` | `ReplaceResourceRequest { yaml, resourceVersion }` (yaml ≤ 1 MiB UTF-8) → `ResourceYamlResponse` of the saved object | 400 `VALIDATION_FAILED` / `CLUSTER_RESOURCE_INVALID` (not one document, kind / name / namespace changed, or the API server's message) / `CLUSTER_RESOURCE_NAMESPACE_REQUIRED`, 403 `CLUSTER_RESOURCE_READ_ONLY` (nodes, namespaces, events, replicasets), 404, **409 `CLUSTER_RESOURCE_CONFLICT`** (changed since it was opened: reload), + list errors |
| DELETE | `/{kind}/{name}?namespace=&uid=` | 204 (background propagation: owned objects are deleted too). With `uid` (the object's `metadata.uid` from the list) only that exact object is deleted (`preconditions.uid`) | 403 `CLUSTER_RESOURCE_READ_ONLY` (nodes, namespaces, events, replicasets), 404, 400, **409 `CLUSTER_RESOURCE_RECREATED`** (`uid` given and the name now belongs to a recreated object, e.g. a StatefulSet pod: nothing was deleted), + list errors |
| POST | `/{kind}/{name}/restart?namespace=` | 204: rolling restart (deployments, statefulsets, daemonsets) | 400 `CLUSTER_RESOURCE_ACTION_UNSUPPORTED` / `CLUSTER_RESOURCE_NAMESPACE_REQUIRED`, 404, + list errors |
| POST | `/{kind}/{name}/scale?namespace=` | `ScaleWorkloadRequest { replicas }` (0–1000) → 204 (deployments, statefulsets) | 400 `VALIDATION_FAILED` / `CLUSTER_RESOURCE_ACTION_UNSUPPORTED`, 404, + list errors |
| GET | `/pods/{name}/logs?namespace=&container=&tailLines=&sinceSeconds=&previous=&timestamps=` | `PodLogResponse { text }`: the last `tailLines` (1–5000, default 500) lines, at most 1 MiB. No follow: the page reads again while Live | 400 `VALIDATION_FAILED` / `CLUSTER_RESOURCE_INVALID` (unknown container, no previous container), 404 `CLUSTER_RESOURCE_NOT_FOUND`, + list errors |

## Bodies

- Every summary has `meta: ResourceMeta { name, namespace, uid, createdAt, appId }`. `appId` is set when a TimeOps
  application deployed the object (label `timeops.io/app`): the UI warns before changing it.
- `PodSummary { status, readyContainers, totalContainers, restarts, podIp, nodeName, containers, containerStates, ownerKind, ownerName, qosClass, cpuUsageMillicores, memoryUsageBytes }`.
  `status` reads like `kubectl get pods` (`CrashLoopBackOff`, `Init:0/1`, `Terminating`, …). `containerStates[]`
  `{ name, state, ready, reason, exitCode, restartCount }` in spec order (init containers excluded), `state`:
  `running` | `waiting` | `terminated` | `unknown` (no status yet). `qosClass`: `Guaranteed` | `Burstable` | `BestEffort`.
- `NodeSummary { ready, unschedulable, roles, kubeletVersion, internalIp, osImage, cpuCapacityMillicores, memoryCapacityBytes, podCapacity, podCount, cpuUsageMillicores, memoryUsageBytes }`.
- `DeploymentSummary { replicas, readyReplicas, updatedReplicas, availableReplicas, images, strategy }`,
  `StatefulSetSummary { replicas, readyReplicas, images }`, `DaemonSetSummary { desired, current, ready, available, images }`,
  `JobSummary { completions, succeeded, failed, active, status, startedAt, completedAt }` (`status`: `Complete`,
  `Failed`, `Suspended`, `Running`).
- `ServiceSummary { type, clusterIp, externalIps, ports[] { name, port, targetPort, protocol, nodePort } }`,
  `IngressSummary { className, hosts, addresses, tls }`.
- `ConfigMapSummary { data, binaryKeys }`, `SecretSummary { type, keys[] { name, bytes } }`,
  `PvcSummary { phase, capacity, accessModes, storageClass, volumeName }`, `NamespaceSummary { phase }`,
  `EventSummary { type, reason, message, objectKind, objectName, count, lastSeenAt }`.
- Usage (`cpuUsageMillicores`, `memoryUsageBytes`) comes from metrics-server (bundled with k3s). When it does not answer,
  the list still succeeds with `metricsAvailable: false` and null usage.

## Rules

- **Secrets:** lists and details never contain values: the Api strips `data`, `stringData`, the
  `kubectl.kubernetes.io/last-applied-configuration` annotation and `managedFields` (Helm release Secrets included).
  Values come only from `GET /secrets/{name}/data` (decoded) and the Secret's YAML (`data` in base64, like kubectl);
  both send `Cache-Control: no-store` and are audited as `secret.reveal`. Everyone signed in may read and change them
  for now; permissions will guard these endpoints (`.RequireAuthorization(...)`) without changing the services.
- **Secret values and deploys:** keys listed in `storeKeys` are filled from a workspace secret by a TimeOps
  application (its managed Secret, or `stringData` of a Secret in a YAML source): its next apply writes that value
  again. Other keys of an application's Secret keep the cluster's value (generated-secret preservation). Pods read a
  changed Secret after a restart (env) or within about a minute (volumes, if the app re-reads the file).
- **ConfigMap values:** not secret, so the detail returns them (the list does too) and nothing is masked or audited
  on read. Changes go through `PATCH /configmaps/{name}/data` (per key) or the YAML editor. Keys an application's
  manifests set come back on its next deploy (the sheet shows the managed warning). Pods read a changed ConfigMap after
  a restart (env) or within about a minute (mounted files; `subPath` mounts never update).
- **YAML editor:** the YAML has no `status`, `managedFields` or last-applied annotation. A save is a `PUT` with the
  `resourceVersion` the editor was opened with; the Api keeps the object's last-applied annotation and status.
- **Audit:** writes (YAML replace, delete, restart, scale, Secret update, ConfigMap update) and Secret reveals are recorded in
  `audit_events` (`docs/database.md`), with key names only.
- **Bulk delete** has no endpoint of its own: the UI calls `DELETE` once per selected object, at most 5 at a time,
  always with `uid`, and reports the outcome in one toast (deleted / already gone (404) / recreated (409) / failed).
  Each delete is audited like a single one (the entry includes the `uid`).
- **Field manager `timeops-ui`** for every write (edit, restart, scale), not `timeops` (deploys). The next deploy of the
  owning application restores the fields its manifests set; fields added by hand stay.
- **Logs** are passed through only: never logged or stored by TimeOps.
- Connection failures do not change the cluster's recorded status (pages poll); `POST /clusters/{id}/test` does.
