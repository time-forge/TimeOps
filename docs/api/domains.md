# Domains API

The workspace's Domains page: every domain of every runtime with its certificate, read-only (domains are created and
changed on the application's Domains tab: Docker in `docs/api/docker.md`). Spec:
`docs/superpowers/specs/2026-12-06-certificates-design.md` (C1). All routes need a session (`docs/api/auth.md`).
Service: `IDomainListService`.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/domains?page&pageSize&search&certStatus&expiringWithinDays&renewalOverdue&sortBy&sortDesc` | `PagedResponse<DomainListItemResponse>` | 400 `VALIDATION_FAILED` (page, pageSize ≤ 100, search ≤ 200, unknown `certStatus`, `expiringWithinDays` outside 0–365), 404 `WORKSPACE_NOT_FOUND` |

`DomainListItemResponse { id, hostname, path, runtime, appId, appName, targetId, targetName, https, generated,
routeStatus, dnsStatus, certStatus, certIssuer, certNotAfter, certCheckedAt, certError, certHint, certRenewBy,
certRenewalOverdue }`:

- `runtime`: `docker` (the domain belongs to a Docker application; `appId` is the Docker application, `targetId` /
  `targetName` its Docker host). Cluster domains join this list later with their own runtime value.
- Statuses and certificate fields mean the same as on `DockerDomainResponse` (`docs/api/docker.md`).
- `search`: part of the hostname, case-insensitive. `certStatus`: one value as the API writes it (`not_checked`).
  `expiringWithinDays`: issued or staging certificates whose `certNotAfter` is within that many days.
  `renewalOverdue=true`: issued or staging certificates past their `certRenewBy` (the proxy's renewal fails).
- `sortBy`: `hostname` (default), `certNotAfter`, `certStatus`, `dnsStatus`, `routeStatus`, `createdAt`; ties by id.
- No SSH and no probe: the list reads stored state only.

## Base domains

A base domain is a domain whose wildcard record (`*.apps.example.com`) the user created at their DNS provider once,
pointing at a Docker host, so applications on that host get `<name>.apps.example.com` without a new record each time.
Spec: `docs/superpowers/specs/2026-12-07-base-domains-design.md` (D2). Service: `IBaseDomainService`. Never connects to
the host; certificates stay per application domain (HTTP-01).

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/base-domains?dockerHostId` | `BaseDomainListResponse { items[] }`: every base domain of the workspace (one Docker host's when given), default first, then by name | 404 `WORKSPACE_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/base-domains` | `CreateBaseDomainRequest { name, dockerHostId, isDefault? }` → `BaseDomainResponse`, checks the wildcard DNS at once | 400 `VALIDATION_FAILED` (empty name or host), 400 `BASE_DOMAIN_INVALID` (not a hostname, longer than 189 characters, sslip.io; `details.name`), 404 `DOCKER_HOST_NOT_FOUND`, 409 `BASE_DOMAIN_TAKEN` (same name on the same host) |
| PUT | `/api/v1/workspaces/{ws}/base-domains/{id}` | `UpdateBaseDomainRequest { isDefault }` → `BaseDomainResponse` | 404 `BASE_DOMAIN_NOT_FOUND` |
| DELETE | `/api/v1/workspaces/{ws}/base-domains/{id}` | → 204. Application domains made from it stay (they are plain hostnames) | 404 `BASE_DOMAIN_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/base-domains/{id}/check` | → `BaseDomainResponse` with a new wildcard check | 404 `BASE_DOMAIN_NOT_FOUND` |

`BaseDomainResponse { id, name, targetType, targetId, targetName, isDefault, dnsStatus, dnsAddresses, dnsCheckedAt,
records[] { type, name, value }, createdAt }`:

- `name`: lowercase, IDN as punycode, without `*.` (a leading `*.` in the request is removed).
- `targetType`: `docker_host` (`targetId` / `targetName` the Docker host). Clusters later.
- `isDefault`: at most one per host. The first base domain of a host is its default; `isDefault: true` on create or
  update moves the default; `false` on update leaves the host without one.
- `dnsStatus`: the wildcard check asks for a random name `timeops-check-xxxxxxxx.<name>` (only a wildcard record
  answers it) and compares with the host's public addresses: `not_checked`, `ok`, `mismatch`, `missing`, `proxied`.
- `records`: the wildcard A / AAAA records to create (`*.apps.example.com`), empty once the check is `ok` or
  `proxied`.
- Audited: `docker.base_domain.create`, `docker.base_domain.update`, `docker.base_domain.delete`.
