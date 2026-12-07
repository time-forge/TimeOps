# Domains API

The workspace's Domains page: every domain of every runtime with its certificate, read-only (domains are created and
changed on the application's Domains tab: Docker in `docs/api/docker.md`). Spec:
`docs/superpowers/specs/2026-12-06-certificates-design.md` (C1). All routes need a session (`docs/api/auth.md`).
Service: `IDomainListService`.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/domains?page&pageSize&search&certStatus&expiringWithinDays&sortBy&sortDesc` | `PagedResponse<DomainListItemResponse>` | 400 `VALIDATION_FAILED` (page, pageSize ≤ 100, search ≤ 200, unknown `certStatus`, `expiringWithinDays` outside 0–365), 404 `WORKSPACE_NOT_FOUND` |

`DomainListItemResponse { id, hostname, path, runtime, appId, appName, targetId, targetName, https, generated,
routeStatus, dnsStatus, certStatus, certIssuer, certNotAfter, certCheckedAt, certError, certHint }`:

- `runtime`: `docker` (the domain belongs to a Docker application; `appId` is the Docker application, `targetId` /
  `targetName` its Docker host). Cluster domains join this list later with their own runtime value.
- Statuses and certificate fields mean the same as on `DockerDomainResponse` (`docs/api/docker.md`).
- `search`: part of the hostname, case-insensitive. `certStatus`: one value as the API writes it (`not_checked`).
  `expiringWithinDays`: issued or staging certificates whose `certNotAfter` is within that many days.
- `sortBy`: `hostname` (default), `certNotAfter`, `certStatus`, `dnsStatus`, `routeStatus`, `createdAt`; ties by id.
- No SSH and no probe: the list reads stored state only.
