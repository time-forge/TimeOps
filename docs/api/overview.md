# Overview API

The Overview page in one call (`docs/superpowers/specs/2026-12-08-overview-by-runtime-design.md`). Needs a session.

| Method | Route | Success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/overview` | `OverviewResponse` | 404 `WORKSPACE_NOT_FOUND` |

```jsonc
{
  "runtimeMode": "docker",                       // the workspace's Settings → Navigation (default docker)
  "servers": { "total": 3, "ready": 2 },
  "runs": {
    "running": 1,                                // kinds shown only (see below)
    "total": 42,
    "recent": [                                  // 5 newest, newest first
      { "kind": "docker_app", "id": "…", "action": "apply", "target": "shop", "status": "succeeded", "queuedAt": "…Z" }
    ]
  },
  "docker": {                                    // null when the mode is kubernetes
    "hostCount": 1, "appCount": 4, "deployedAppCount": 3,
    "hosts": [ { "id": "…", "name": "prod", "dockerVersion": "27.3.1", "appCount": 4, "checkError": null, "checkedAt": "…Z" } ]
  },
  "kubernetes": null                             // null when the mode is docker; else clusterCount, readyClusterCount, nodeCount, clusters[]
}
```

- `runs.recent[].kind`: `provision` (always; `action` = profile, `target` = server) → `/runs/{id}`; `docker_app`
  (with Docker; `action` = mode) → `/docker-app-runs/{id}`; `application` (with Kubernetes) → `/application-runs/{id}`.
- `docker.hosts` / `kubernetes.clusters`: the first 8 by name; counts cover all. TimeOps' own system app (instance
  domain) is not counted.
- `kubernetes.clusters[]`: `{ id, name, status: unknown | ready | unreachable, kubeVersion, nodeCount }`.
