# Base domains (D2)

Status: decided 2026-12-07, built the same day. Phase D2 of `2026-12-05-docker-domains-design.md` ("App domain" per
host), renamed **base domain** (an "app domain" reads like a domain of an application).

## Intent

A user creates one wildcard DNS record, `*.apps.example.com → <Docker host IP>`, and from then on gives any application a
real domain without touching DNS again: `shop.apps.example.com`, `blog.apps.example.com`, each with its own HTTP-01
certificate. Typing the full hostname already works today; base domains make it quick (pick a suffix, type a label),
check the wildcard once, and let "Generate domain" produce a real HTTPS name instead of sslip.io.

Non-goals (later phases): DNS provider automation (D3), a wildcard **certificate** (D4, DNS-01), cluster targets
(the column exists, unused).

## Decisions

| Topic | Decision | Why |
|---|---|---|
| Storage | One table `base_domains` for every runtime: `docker_host_id` **or** `cluster_id` (check constraint: exactly one), composite FKs to the target, cascade | A base domain is "a wildcard pointing at a proxy"; only app domains differ per runtime (route files vs Ingress). Real FKs keep cascades and tenant safety |
| Scope | Per target (Docker host now), many per host, one `is_default` (the suffix picked first) | A wildcard points at one IP: a suffix offered for another host would not reach its proxy |
| Name | `Hostname` rules, at most 189 characters (253 − 63 − 1: room for one label), unique per target | A generated `<label>.<base>` must stay a valid hostname |
| Wildcard check | DNS check of a random label (`timeops-check-<8 hex>.<base>`) against the host's public addresses; stored (`dns_status`, `dns_addresses`, `dns_checked_at`); never blocks a save | Reuses `IDomainDnsChecker`; a random label only resolves through the wildcard |
| Domains made from it | Ordinary rows of `docker_application_domains` (no FK to the base domain): deleting or renaming a base domain never touches them | They are plain hostnames; the route sync and certificates stay unchanged |
| Generate domain | Host with a default base domain → `<app name>.<base>`, HTTPS on, a normal (not `generated`) domain; else sslip.io as before | Real DNS: DNS check and certificate apply |
| UI | Networking › Domains gets tabs **Domains** (the list, unchanged) and **Base domains** (manage, every target); the Docker host page links there; the Add domain dialog offers `[label][.base ▾ | Custom]` | Networking owns domains for every runtime; each page does its own job |
| API | `/api/v1/workspaces/{ws}/base-domains` (`GET ?dockerHostId=`, `POST`, `PUT /{id}`, `DELETE /{id}`, `POST /{id}/check`) | Workspace level: the Domains page lists every target |
| Audit | `docker.base_domain.create` / `update` / `delete`, category Docker (the only target now) | |

## Kubernetes later

`cluster_id` gets used: the expected addresses are the cluster's ingress (k3s Traefik / load balancer) instead of the
host's public IPs; cluster application domains (`application_domains`) offer the cluster's base domains the same way.
D3 adds `dns_credential_id`, D4 the wildcard certificate state, both on `base_domains` for every target.

## Code

- `BaseDomain` (Domains), `IBaseDomainRepository` (Domains/Repositories) → `BaseDomainRepository` (Infra).
- `IBaseDomainService` (Application/Features/DomainNames) → `BaseDomainService` (Infra/Services/DomainNames).
- `BaseDomainEndpoints` (Api). `DockerAppDomainService.GenerateAsync` asks the repository for the host's default.
- Frontend: `routes/_app/domains/index.tsx` (tabs), `components/domains/base-domains.tsx`, the Add domain dialog's suffix
  select (`docker-domains.tsx`), a link on the Docker host page.
