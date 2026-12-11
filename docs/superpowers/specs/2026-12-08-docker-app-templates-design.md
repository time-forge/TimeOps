# Docker app templates: pgAdmin, CloudBeaver, Redis Insight, Uptime Kuma, n8n, NocoDB, Umami, WordPress, Teable, NocoBase, Grist

Status: built (2026-12-08). Builds on `2026-12-04-docker-templates-design.md` and
`2026-12-08-docker-shared-network-design.md`.

## Problem

The built-in templates are databases. Users also want the tools around them (a web admin UI per engine) and common
single-container apps. Two things the database templates never needed: a database admin UI must reach the databases
(the shared network), and a web app is reached through a domain whose port should be right without a guess.

## Decisions

| Topic | Decision | Why |
|---|---|---|
| Which | **pgAdmin, CloudBeaver, Redis Insight, Uptime Kuma, n8n, NocoDB, Umami, WordPress, Teable, NocoBase, Grist** (category `application`) | Tools for the database templates, the monitoring app most installs start with, workflow automation, and a spreadsheet interface on databases |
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
| `nocodb` | `nocodb/nocodb:2026.11.0` (`2026.10.1`) + `postgres:16-alpine` | `nocodb:8080` | version, public URL, JWT secret, database password, host port | `/usr/app/data`, PostgreSQL data |
| `wordpress` | `wordpress:7.1` (`7`, `6.9`) + `mariadb:11.8` | `wordpress:80` | version, database password, database root password, host port | `/var/www/html` (themes, plugins, uploads), MariaDB data |
| `umami` | `ghcr.io/umami-software/umami:3.5.1` (`3.5.0`) + `postgres:16-alpine` | `umami:3000` | version, app secret, database password, host port | PostgreSQL data |
| `nocobase` | `nocobase/nocobase:2.2.57` (`2.2`, `latest`) + `postgres:16-alpine` (`wal_level=logical`) | `nocobase:80` | version, administrator email, administrator password, timezone, app key, database password, host port | `/app/nocobase/storage`, PostgreSQL data |
| `grist` | `gristlabs/grist:1.7.23` (`1`, `stable`) | `grist:8484` | version, administrator email, public URL, boot key, session secret, formula sandbox, timezone, host port | `/persist` (documents and the SQLite home database) |
| `appsmith` | `appsmith/appsmith-ce:v2.7.3` (`latest`) | `appsmith:80` | version, host port | `/appsmith-stacks` (built-in database, Redis, generated keys, configuration); about 2 GB of memory; administrator on the first visit |
| `databasus` | `databasus/databasus:v3.78.0` (`latest`) | `databasus:4005` | version, host port | `/databasus-data` (its own state; backups too when stored locally); administrator = first sign-up; reaches other applications' databases over the shared network |
| `ntfy` | `binwiederhier/ntfy:v2.38.4` (`v2`) | `ntfy:80` | version, public URL, access without sign-in (default `deny-all`), timezone, host port | `/var/cache/ntfy` (message cache), `/var/lib/ntfy` (users); first user created in the Exec tab (`ntfy user add --role=admin`); attachments off (they need a base URL) |
| `prometheus` | `prom/prometheus:v3.16.0` (`v3`) | `prometheus:9090` | version, scrape targets (`host:port` list), scrape interval, retention, host port | `/prometheus` (time series); `prometheus.yml` generated by the entrypoint from the inputs on every start (itself + the targets); no login, so no port by default |
| `grafana` | `grafana/grafana:13.3.3` (`13.3`), v2 | `grafana:3000` | version, administrator user and password (generated), Prometheus URL, Loki URL, public URL, host port | `/var/lib/grafana` (SQLite); with a Prometheus URL the entrypoint writes a provisioning file naming `$PROMETHEUS_URL` (Grafana expands it), else an empty one: sources added by hand are never touched |
| `node-exporter` | `prom/node-exporter:v1.13.1` (`v1`) | `node-exporter:9100` | version, host port | no volume; `/` bind-mounted read-only at `/host` (`--path.rootfs`), `pid: host`; no `rslave` (needs `/` to be a shared mount); network numbers are the container's |
| `loki` | `grafana/loki:3.7.11` (`3.7`) | `loki:3100` | version, retention, host port | `/loki`; the image's `local-config.yaml` plus flags (retention through the compactor, usage reporting off); distroless: no health check |
| `alloy` | `grafana/alloy:v1.22.1` (`v1.22`) | `alloy:12345` (its UI) | version, Loki URL, host label | `/var/lib/alloy/data` (read positions); `/var/lib/docker/containers` read-only, no `docker.sock`: the entrypoint lists containers every 15 s from `config.v2.json` into a `discovery.file` target file (labels `container`, `container_id`, `compose_project`, `compose_service`, only `[A-Za-z0-9_.-]`), `filename` dropped; health check with bash `/dev/tcp` |
| `gitea` | `gitea/gitea:28.4.0` (`28.4`; not `-rootless`) + `postgres:16-alpine` | `gitea:3000` | version, administrator user, email and password (generated), public URL, SSH host port, host port, database password | `/data` (repositories, `app.ini`), PostgreSQL data; install page skipped (`INSTALL_LOCK`), configuration from `GITEA__section__KEY` variables; the entrypoint derives `DOMAIN` / `SSH_DOMAIN` from the public URL, sets `DISABLE_SSH` when no SSH host port is given, and creates the administrator in the background once `/api/healthz` answers (`gitea admin user create` as the `git` user, only when that user is missing: idempotent on restart); sign-up off; SSH (container port 22) only through the SSH host port (domains are HTTP); Actions runners not included (they need `docker.sock`) |
| `keycloak` | `quay.io/keycloak/keycloak:26.8.2` (`26.8`) + `postgres:16-alpine` | `keycloak:8080` | version, administrator user and password (generated; no `$`), public URL, Java heap (default 768 MiB), host port, database password | PostgreSQL data only; heap capped with `JAVA_OPTS_KC_HEAP` (`-Xms64m -Xmx<heap>m`: without a container limit the image sizes it from the whole host's memory, 70 %, which froze a shared 8 GB server on the first start); production mode (`kc.sh start`, built on the first start), plain HTTP behind the proxy (`KC_HTTP_ENABLED`, `KC_PROXY_HEADERS=xforwarded`); `KC_HOSTNAME` = public URL (the token issuer), else taken from each request (`KC_HOSTNAME_STRICT=false`); administrator = Keycloak's bootstrap admin (first start only); its configuration expands expressions in values (`$$` becomes `$`), so the password pattern refuses `$`; health = `GET /realms/master` answers 200 on 8080 over bash `/dev/tcp` (`/health/ready` says UP while the first start still migrates and 8080 answers 503) |
| `phpmyadmin` | `phpmyadmin:5.2.3` (`5.2`; Apache variant) | `phpmyadmin:80` | version, default server (optional), upload limit (default 64 MiB), host port | none (stateless); `PMA_ARBITRARY=1`: the sign-in page takes any server, `PMA_HOST` is used when that field is left empty; no login of its own (database users) |
| `ghost` | `ghost:6.83.0` (`6`) + `mysql:8.4` | `ghost:2368` | version, public URL (required, default `http://localhost:2368`), database password, database root password, host port | `/var/lib/ghost/content`, MySQL data; production mode needs MySQL 8 (SQLite is development only); `url` = the address Ghost writes into links and redirects to; owner = whoever opens `/ghost` first; health = node GET of `/ghost/api/admin/site/` with url's host and `X-Forwarded-Proto` must answer 200 (otherwise Ghost answers 301 to url); MySQL health = a query over TCP (the entrypoint's temporary server has no network) |
| `directus` | `directus/directus:12.7.0` (`12`) + `postgres:16-alpine` | `directus:8055` | version, administrator email and password (generated), token secret (generated), public URL (optional), database password, host port | `/directus/uploads`, `/directus/extensions`, PostgreSQL data; administrator from `ADMIN_*` on the first start; health = `/server/ping` answers `pong` (Directus 12 answers `/server/health` with 403 without a sign-in) |
| `healthchecks` | `healthchecks/healthchecks:v5.0.3` (`v5.0`) | `healthchecks:8000` | version, public URL (required, default `http://localhost:8000`), administrator email and password (generated), secret key (generated), host port | `/data/hc.sqlite` (`/data` belongs to the image's user); the command creates the administrator (`manage.py createsuperuser`, "already taken" on later starts) before the image's `run.sh`; sign-up closed; `ALLOWED_HOSTS=*` (host port and domain), `SECURE_PROXY_SSL_HEADER` for HTTPS forms behind the proxy; 2 web workers; no mail settings (password sign-in works); health = the image's `fetchstatus.py` (`/health`) |
| `metabase` | `metabase/metabase:v0.65.9.3` (`v0.65.x`) + `postgres:16-alpine` | `metabase:3000` | version, Java heap (default 1024 MiB), encryption key (generated, never changed), database password, host port | PostgreSQL data (Metabase's own: questions, dashboards, users); heap capped with `JAVA_OPTS=-Xmx<heap>m` (same reason as Keycloak; about 1.25 GB in all at 1024); administrator = whoever opens it first; health = `/api/health` |
| `vaultwarden` | `vaultwarden/server:1.37.5` (`1.37.5-alpine`; no minor-only tag) | `vaultwarden:80` | version, public URL (HTTPS only, optional), open sign-up (`true` / `false`), host port | `/data` (SQLite, attachments, keys); the web vault needs HTTPS (browser crypto); admin page off (no `ADMIN_TOKEN`); health = the image's `/healthcheck.sh` |
| `docker-registry` | `registry:3.1.4` (`3`) + `httpd:2.4-alpine` sidecar `app_auth` | `registry:5000` | version, username (`registry`), password (generated; no `:`), host port | `/var/lib/registry`; htpasswd (bcrypt) written by the sidecar from the inputs into the `auth` volume, then it sleeps (a container that exited would make the app degraded); the registry waits for it (healthy) and carries `TIMEOPS_AUTH_CHANGED` (username and password) so a changed login recreates it; delete enabled, space freed by `registry garbage-collect` in the Exec tab; `docker push` needs HTTPS |
| `teable` | `ghcr.io/teableio/teable:release.2026-12-08T14-03-22Z.4257` (`latest`; tags are `release.<date>.<build>`) + `postgres:16-alpine` + `redis:7-alpine` | `teable:3000` | version, public URL, timezone, secret key, sandbox secret, database password, Redis password, host port | `/app/.assets`, PostgreSQL data, Redis data |
| `n8n` | `n8nio/n8n:2.47.7` + `n8nio/runners` (same tag; `stable`) + `postgres:16-alpine` | `n8n:5678` | version, public URL, secure cookie, timezone, encryption key, database password, runner token, host port | `/home/node/.n8n`, PostgreSQL data |

### WordPress

| Topic | Decision | Why |
|---|---|---|
| Database | **Its own MariaDB 11.8** (user and database `wordpress`); WordPress waits for it to be healthy (`healthcheck.sh`) | WordPress needs MySQL or MariaDB; MariaDB escapes its SQL, so passwords need no pattern |
| HTTPS behind the proxy | No extra setting | The official image's `wp-config.php` trusts `X-Forwarded-Proto` |
| First visitor | Runs the installer and creates the administrator; the template and port descriptions say to do it right after the first apply | No setting for it in the image |
| Health | `curl -f` on the site (the installer's redirect counts as up) | Same check as the public catalog's |

### NocoBase

| Topic | Decision | Why |
|---|---|---|
| Database | **Its own PostgreSQL 16** (`app_db`, `wal_level=logical` like NocoBase's own setup) through `DB_HOST` / `DB_USER` / `DB_PASSWORD` (separate variables: no password pattern) | NocoBase's recommended database |
| Administrator | `INIT_ROOT_EMAIL` / `INIT_ROOT_PASSWORD` from inputs (email, generated password); NocoBase's users plugin reads them on its first install | Without them every install would sign in with the published default `admin@nocobase.com` / `admin123` |
| App key | Generated secret input, `APP_KEY` | Signs user tokens |
| Health | None (no documented endpoint); `compose up --wait` waits for the container to run | No check rather than a guessed one |

### Grist

| Topic | Decision | Why |
|---|---|---|
| Containers | **One**: the home database is SQLite in `/persist`; the title says it ("Grist (SQLite)") and the description names what is missing | PostgreSQL and Redis are optional for Grist (Redis adds webhooks and notifications); later inputs if asked |
| Sign-in | None at first (Grist's own default); a generated **boot key** (`GRIST_BOOT_KEY`) opens the Admin Panel to configure it; the template, its description and the port's description say so | Grist configures authentication in its Admin Panel; a known boot key avoids reading container logs |
| Administrator | `GRIST_DEFAULT_EMAIL` from an input | The address that holds the admin rights |
| Session secret | Generated secret input, `GRIST_SESSION_SECRET` | Signs sessions |
| Sandbox | Select `gvisor` (default) / `pyodide` | gVisor needs XSAVE on x86-64; pyodide runs everywhere |
| Health | `node` GET `/status` | Same check as the public catalog's |

### Teable

| Topic | Decision | Why |
|---|---|---|
| Database and cache | **Its own PostgreSQL and Redis** (`app_db`, `app_cache`) through `PRISMA_DATABASE_URL` and `BACKEND_CACHE_REDIS_URI`, both passwords limited to `^[A-Za-z0-9._~-]{8,128}$`; Teable waits for both to be healthy | Teable's standalone setup always runs both; both passwords travel inside a URL |
| Redis password | Written to a config file inside the container at start, like the Redis and Valkey templates | Never on a command line (`ps` shows it) |
| Secret key | Generated secret input, `SECRET_KEY` | Signs sessions and encrypts stored credentials; changing it makes them unreadable, so the description says to keep it |
| Public URL | `PUBLIC_ORIGIN`, **required**, default `http://localhost:3000`; changed when a domain is added | Teable refuses to start without it (config validation; seen 2026-12-09) |
| Sandbox secret | Generated secret input, `SANDBOX_JWT_SECRET` (the script sandbox runs in the same container, so one variable serves both sides) | Unset, Teable falls back to a value published in its source history, so anyone could forge sandbox tokens |
| Mail | Not in the template | Optional; added later as inputs if asked |
| Health | `curl -f` on port 3000 | Same check as the public catalog's |

### Umami

| Topic | Decision | Why |
|---|---|---|
| Database | **Its own PostgreSQL** (user and database `umami`) through `DATABASE_URL`, password limited to `^[A-Za-z0-9._~-]{8,128}$` | Umami 3 runs on PostgreSQL only (the `mysql-*` image tags stop at 2.20); same shape as NocoDB |
| App secret | Generated secret input, 64 characters (`APP_SECRET`) | Signs sessions |
| First sign-in | Umami's own `admin` / `umami`; the template and port descriptions say to change it right after the first apply | No setting for it in the image |
| Logo | Recoloured from white to a neutral grey | Readable in both themes |

### NocoDB

| Topic | Decision | Why |
|---|---|---|
| Database | **Its own PostgreSQL** (service `postgresql`, user and database `nocodb`) through `NC_DB` (`pg://postgresql:5432?u=nocodb&p=…&d=nocodb`), not the SQLite file a single container would use | NocoDB recommends PostgreSQL for its own data; same shape as n8n |
| Password | Pattern `^[A-Za-z0-9._~-]{8,128}$` (generated values are letters and digits) | It travels inside the `NC_DB` URL: `&`, `?`, `@` or `/` would break it |
| Other databases | NocoDB joins the shared network (web section), so other applications' databases are added as data sources by app name | Turns the database templates into spreadsheets |
| JWT secret | Generated secret input (`NC_AUTH_JWT_SECRET`) | Stable across restarts; changing it signs everyone out |
| First visitor | Creates the super admin; the port description says to do it right after the first apply | No setting for it in the image |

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

## Private service names (2026-12-09)

The web service is on two networks, the app's own and `timeops-network`, and Docker's DNS answers a name from either.
WordPress's private database service was called `mariadb`; on a host with another application named `mariadb` (its
alias on the shared network), WordPress reached that application's database and failed to connect. The private
services of the templates with a web or connection service are therefore named with an underscore, which no
application name has: `app_db` (n8n, NocoDB, Umami, WordPress, Teable, NocoBase), `app_cache` (Teable) and `task_runners` (n8n); n8n and NocoDB move to version 2 (Umami, WordPress, Teable and NocoBase were added with these names).
The same `app_db` in several applications never mixes up: each one lives on its own application's network, and private
services never join the shared network. An app already deployed recreates its database container under the new name on
its next apply; the data stays (the volume `db` keeps its name). A test keeps every template to this rule.

## Tests

- `BuiltInAppTemplates_RenderWithDefaults_AndDescribeTheirWebInterface`: the four render, have no connection, a `web`
  section, and join the shared network through it.
- `Parse_BadWeb_Throws`: unknown service, port out of range, unknown key.
- `ApplyTemplateWithWeb_JoinsUnderTheAppName_WithoutAConnection`: a pgAdmin app joins `timeops-network` as its app name.

The user installs the four on a real host and reports problems (2026-12-08); no real-Docker test was run for them.
