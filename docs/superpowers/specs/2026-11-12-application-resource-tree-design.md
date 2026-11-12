# Application resource tree and live health (design, 2026-11-12)

Phase 1 of item 1 in `docs/application-delivery.md` ("Live status, resource tree, full diff"): the application page
shows the live objects of an application as a graph / tree with health per object, like Argo CD's application view.
The UI follows the KubeLens mock (Argo CD style); the logic is what TimeOps already has.

## Scope

| In phase 1 | Later |
|---|---|
| Live tree of the application's objects and their children, health per node, application health | Refresh (render + dry run) to detect drift, full diff |
| `sourceChanged`: the source or groups differ from the last successful apply (no render needed) | Status summary stored on `applications` for list badges and filters |
| ReplicaSet in the resource catalog (read only), so its node opens like the others | Selective sync per node, auto-sync, ignore differences |
| UI: graph and tree, node click opens the existing resource sheet (restart, scale, logs, shell, YAML, delete); History with Rollback (the API exists) | |

Sync = the existing **Plan** and **Apply**; restart, scale, logs, shell and YAML = the existing cluster resource
actions. Nothing is stored by this phase (no migration).

## Tree

`GET /api/v1/workspaces/{ws}/applications/{id}/resources` → `AppResourceTreeResponse`.

- **Managed nodes**: every item of the application's inventory (what the last apply owns), read live (`GET`). Not
  found → a node with health `missing` (no uid). A kind the cluster no longer serves → `unknown`.
- **Children**, matched by `metadata.ownerReferences[].uid`, listed per namespace of the managed objects (capped,
  `truncated` beyond): Deployment → ReplicaSet → Pod; StatefulSet / DaemonSet / Job → Pod; CronJob → Job → Pod;
  Service → EndpointSlice. Children are not in the inventory (TimeOps never prunes them).
- The engine (`TimeOps.Kubernetes/Tree`) builds it from a session; Infra loads the application and its cluster. Nothing
  is cached or stored; the UI polls (like the cluster pages, paused by Live).
- Node: `uid`, `apiVersion`, `kind`, `namespace`, `name`, `parentUids`, `managed`, `health`, `healthMessage`,
  `createdAt`, `resourceKind` (the cluster page slug, to open the sheet; null for kinds without a page), and display fields: `ready` (`1/1`, `2/2`), `status` (pod status like kubectl: `Running`,
  `CrashLoopBackOff`), `restarts`, `revision` (`deployment.kubernetes.io/revision`), `images`, `serviceType`, `ports`.
  No Secret or ConfigMap data, no env values: names and counts only.

## Health

Tree health is separate from the apply health (`HealthChecks`, used by `HealthWaiter`), which stays as it is.

| Kind | Rule |
|---|---|
| Deployment, StatefulSet, DaemonSet, Job, PVC, CRD | `HealthChecks.Evaluate`; Deployment `spec.paused` → `suspended` |
| ReplicaSet | ready = desired → healthy, else progressing |
| Pod | Succeeded / Running and ready → healthy; a container waiting in CrashLoopBackOff, ImagePullBackOff, ErrImagePull, CreateContainerConfigError, CreateContainerError, InvalidImageName, or phase Failed → degraded; otherwise progressing |
| CronJob | `spec.suspend` → suspended, else healthy |
| Service | `LoadBalancer` without `status.loadBalancer.ingress` → progressing, else healthy |
| Other | healthy |

Application health = the worst managed node: degraded > missing > unknown > progressing > suspended > healthy. No
inventory (never applied, or uninstalled) → `missing`.

## sourceChanged

`AppResponse.sourceChanged`: something is deployed (inventory not empty), and the application's current source differs from the last successful
apply's snapshot: source type, repository, chart, version, YAML, values (compared decrypted: each save re-encrypts),
managed Secret, or secret groups (order included). With `secretsChanged`, the page shows "Synced to revision N" or
"Changes not applied" without rendering. Drift made in the cluster is only found by **Plan** until Refresh exists.

## Errors

`APP_NOT_FOUND`; cluster errors as on the cluster pages (`CLUSTER_NOT_FOUND`, `CLUSTER_UNREACHABLE`,
`CLUSTER_KUBECONFIG_UNREADABLE`, `CLUSTER_RESOURCE_FORBIDDEN`).
