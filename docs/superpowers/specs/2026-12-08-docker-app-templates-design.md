# Docker app templates: pgAdmin, CloudBeaver, Redis Insight, Uptime Kuma, n8n

Status: built (2026-12-08). Builds on `2026-12-04-docker-templates-design.md` and
`2026-12-08-docker-shared-network-design.md`.

## Problem

The built-in templates are databases. Users also want the tools around them (a web admin UI per engine) and common
single-container apps. Two things the database templates never needed: a database admin UI must reach the databases
(the shared network), and a web app is reached through a domain whose port should be right without a guess.

## Decisions

| Topic | Decision | Why |
|---|---|---|
| Which | **pgAdmin, CloudBeaver, Redis Insight, Uptime Kuma, n8n** (category `application`) | Tools for the database templates, the monitoring app most installs start with, and workflow automation |
| Source | The compose files of a public catalog of self-hosted templates, rewritten in the TimeOps template format (inputs, capped logs, optional host port, health check kept) | Known-good images, health checks and paths; not tested here before the user installs them |
| `web` section | New optional template section `web: { service, port }`: the application's web interface | A domain defaults to that service and port (`DockerAppDomainService.DefaultPortFor`: web, then connection, then the first container port); pgAdmin's image exposes 80 and 443, so "first port" could pick 443 |
| Shared network | A template joins `timeops-network` under the application name when it has a `connection` **or** a `web` section (`DockerTemplate.SharedNetworkService`: the connection's service, else the web's) | An admin UI must reach the databases by their app name (`postgres:5432`); Uptime Kuma monitors the other apps the same way |
| Logins | pgAdmin: login email + password inputs (`PGADMIN_DEFAULT_*`, read on the first start). CloudBeaver: administrator + password inputs (`CB_ADMIN_NAME` / `CB_ADMIN_PASSWORD`), so its setup page is never open to the first visitor. Uptime Kuma: no setting exists; the description says to create the administrator right after the first apply, before a public domain | A web app on a public domain must not be claimable by whoever opens it first |
| Redis Insight | No login of its own: the host port stays optional and empty by default, with a warning (like Chroma); `RI_ENCRYPTION_KEY` (a generated secret input) encrypts the saved connection passwords | The user decides to publish it; the template informs |
| Logos | pgAdmin uses the PostgreSQL logo; CloudBeaver recoloured from white; Redis Insight a PNG embedded in an SVG; Uptime Kuma as is | Readable in both themes |

## Templates

| Template | Image (suggestion) | Web | Inputs | Data |
|---|---|---|---|---|
| `pgadmin` | `dpage/pgadmin4:9.19` (`9`) | `pgadmin:80` | version, login email (`admin@example.com`), login password, host port | `/var/lib/pgadmin` |
| `cloudbeaver` | `dbeaver/cloudbeaver:26.3` (`26.2.5`; no major-only tag, and `26.2` does not exist either) | `cloudbeaver:8978` | version, administrator (`cbadmin`), administrator password, host port | `/opt/cloudbeaver/workspace` |
| `redisinsight` | `redis/redisinsight:3.10` (`2.70`) | `redisinsight:5540` | version, encryption key, host port | `/data` |
| `uptime-kuma` | `louislam/uptime-kuma:2` (`1`) | `uptime-kuma:3001` | version, host port | `/app/data` |
| `n8n` | `n8nio/n8n:2.47.7` + `n8nio/runners` (same tag; `stable`) + `postgres:16-alpine` | `n8n:5678` | version, public URL, secure cookie, timezone, encryption key, database password, runner token, host port | `/home/node/.n8n`, PostgreSQL data |

### n8n

| Topic | Decision | Why |
|---|---|---|
| Database | **Its own PostgreSQL inside the application** (service `postgresql`, user and database `n8n`, password a generated secret input); n8n waits for it to be healthy | One click and it runs, as n8n documents it. Choosing an existing PostgreSQL application (host, user, a database created for n8n) is a later feature for every app that needs one |
| Containers | n8n, `task-runners` (n8n 2.x runs Code node JavaScript and Python in a separate container, broker on 5679, shared token), `postgresql`. Only n8n joins the shared network | The database stays private to the application |
| Encryption key | A generated secret input (`N8N_ENCRYPTION_KEY`), not left to n8n | n8n would otherwise generate one into its volume; set here it survives a lost volume file and is the same for every container |
| Public URL | Optional input (`WEBHOOK_URL`, `N8N_EDITOR_BASE_URL`), empty until a domain exists: the user adds the domain, sets the URL, applies | TimeOps adds domains after the application exists |
| Secure cookie | Select `true` (default) / `false` (`N8N_SECURE_COOKIE`) | n8n refuses sign-in over plain HTTP with secure cookies; `false` only for the HTTP host port |
| Version | `2.47.7` by default (n8n 3.x exists; the runner settings follow the 2.x documentation) | Known-good with this runner configuration |
| Resource limits | Apply to each of the three containers | The renderer writes them under every service |

## Tests

- `BuiltInAppTemplates_RenderWithDefaults_AndDescribeTheirWebInterface`: the four render, have no connection, a `web`
  section, and join the shared network through it.
- `Parse_BadWeb_Throws`: unknown service, port out of range, unknown key.
- `ApplyTemplateWithWeb_JoinsUnderTheAppName_WithoutAConnection`: a pgAdmin app joins `timeops-network` as its app name.

The user installs the four on a real host and reports problems (2026-12-08); no real-Docker test was run for them.
