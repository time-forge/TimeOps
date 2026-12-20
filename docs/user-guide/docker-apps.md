# Docker apps

A **Docker app** is a Docker Compose file that TimeOps deploys to a server running Docker, without Kubernetes. TimeOps
connects over SSH, like it does for provisioning; nothing is installed on the server (no agent).

## 1. Prepare the server

- Add the server in **Servers** (SSH key or password, trusted host key).
- Install Docker: run the `docker` provisioning profile on it (**Servers → the server → Run a profile**), or install
  Docker and the Compose plugin yourself.
- The login user must reach Docker: either it is in the `docker` group (log in again after adding it), or it may run
  `sudo -n docker` without a password. TimeOps tries the first, then the second.

## 2. Add a Docker host

**Docker hosts → Add Docker host**, pick the server. TimeOps checks Docker right away and shows the Docker and Compose
versions, or why the check failed (no Docker, no access). **Check** again after fixing it.

## 3. Create a Docker app

**Docker apps → New Docker app**, then pick the **Configuration source**: **From a template** (below) or
**Compose file**:

| Field | Value |
|---|---|
| Docker host | the host of step 2 |
| Name | lowercase letters, digits and `-` (e.g. `shop`): the compose project name on the server; it never changes |
| Start timeout | how long an apply waits for the services to run (and be healthy when they have a health check) |
| Compose file | your `compose.yaml` |

The compose file is stored encrypted. On the server it is written to `~/.timeops/docker/<name>/compose.yaml` (only
the login user can read it): relative paths and bind mounts (`./data:/data`) are inside that directory.

#### Data, directories and config files in a compose file

A compose app keeps its data the way Docker Compose does; TimeOps adds nothing in between:

```yaml
services:
  web:
    image: nginx:1.27
    volumes:
      - data:/var/lib/app            # a named volume: Docker manages it (recommended for app data)
      - ./uploads:/app/uploads       # a directory of the server: ~/.timeops/docker/<name>/uploads
    configs:
      - source: site
        target: /etc/nginx/conf.d/default.conf
configs:
  site:
    content: |                       # a config file written from the compose file itself
      server {
        listen 80;
        location / { root /usr/share/nginx/html; }
      }
volumes:
  data:
```

- **Named volume** (`data:`): Docker keeps it under its own storage and copies the image's files into it the first
  time. Best for an app's data; it shows in the **Volumes** tab, with its size, a backup command and delete.
- **Directory** (`./uploads`, a bind mount): a folder of the server inside the app's directory, handy to put files in
  or take them out over SSH. Docker creates a missing folder **owned by root**: when the app runs as another user and
  cannot write there, create it first on the server (`mkdir -p ~/.timeops/docker/<name>/uploads`) and give it to that
  user (`sudo chown 1000:1000 …`, the user id the image documents). It shows under **Bind mounts** in the Volumes tab;
  TimeOps never deletes it.
- **Config file** (`configs:` with `content:`, Docker Compose 2.23 or later): the file's text lives in the compose file,
  so it is stored encrypted with it, applied with it and shown in Plan. `${{ secrets.NAME }}` works inside it (the
  value comes from the secret at apply time, never stored in the file), and so does `${{ vars.NAME }}`. A new value of
  either recreates the containers using the config on the next apply. Other edits of the text do not: give the config a
  new name. For small text files only: the whole compose file is limited to 64,000 bytes. Large or binary files (images, models, data sets) go in a volume or a directory.
- Avoid absolute host paths (`/etc:/etc`, `/:/host`): a container then reads or changes the server itself.

### From a template

**From a template** creates a ready-made app from a form instead of a compose file: choose the template in the
**Template** list, then fill its form. Or start from **Docker → Templates**: the templates as cards; select one and
**Deploy** opens this form with it chosen. **PostgreSQL**:

| Field | Value |
|---|---|
| Version | pick `18-alpine`, `17-alpine` or `16-alpine` (each follows the newest release of its major version on every apply), or type any image tag, e.g. `17.2-alpine` to pin one release. `latest` is accepted but pulls the newest image on every apply: a new major version may not start on the existing data |
| User, Database | defaults `postgres` and `app` |
| Password | leave empty to generate 32 letters and digits, type one, or use a workspace secret: `${{ secrets.NAME }}` (**Insert secret** writes it) |
| Port | optional: publishes PostgreSQL on this port of the server (empty = reachable only from containers of the same app) |

A generated or typed password is stored **encrypted on the app** (not on the Secrets page): on the app's **Configuration** tab the
eye shows it and the copy button copies it (each is recorded in the audit log). A password written as
`${{ secrets.NAME }}` (the whole value; spaces inside the braces are fine) is that workspace secret instead, resolved
from the app's variable group on every apply. Anything else that contains `${{` is refused, so a mistyped reference never
becomes the password.

The other templates work the same way (empty password = generated; the port is optional):

| Template | Fields | Connection |
|---|---|---|
| **MySQL** | version `8.4` (LTS) or `9`; database and user (default `app`, not `root`); password and root password (without `'` or `\`: the MySQL image cannot take them) | `mysql://app:…@host:3306/app` |
| **Redis** | version `8-alpine` or `7-alpine`; password (required by Redis); append-only persistence | `redis://:…@host:6379` |
| **MongoDB** | version `8.0`, `8.0.40` or `7.0` (MongoDB 8.0 refuses to start on Linux kernels 6.19 to 7.0.13. On Ubuntu 26.04, `8.0.40` runs when `/proc/version_signature` ends in 7.0.14 or later, which older 8.0 releases cannot read; otherwise pick `7.0`); user (root, default `admin`), database (default `app`), password | `mongodb://admin:…@host:27017/app?authSource=admin` |
| **MariaDB** | version `11.8` or `11.4` (both LTS); database and user (default `app`, not `root`); password and root password (any character) | `mysql://app:…@host:3306/app` |
| **Dragonfly** | Redis-compatible, faster; version `v1.34.2`; password; a snapshot every 5 minutes and on stop. Needs **more than 256 MB per CPU core** it uses: with a memory limit, set a CPU limit too (e.g. 1 core with 512 MB), or it refuses to start | `redis://:…@host:6379` |
| **ClickHouse** | analytics database; version `25.8` or `25.3` (both LTS); database and user (default `app`, not `default`); password (without `]]>`); two optional ports: native (9000) and HTTP (8123). Give it 1 GB of memory or more for real queries | `clickhouse://app:…@host:9000/app` (HTTP clients: port 8123) |
| **Qdrant** | vector database; version `v1.20.3`; API key (clients send it in the `api-key` header); optional ports: HTTP and dashboard (6333, dashboard at `/dashboard`) and gRPC (6334) | `http://host:6333` |
| **Chroma** | vector database; version `1.5.9`. **No authentication**: anyone who reaches its port can read and change every collection, so leave the port empty unless a firewall or VPN protects it (apps on the same server reach it without a port) | `http://host:8000` |
| **Valkey** | the open-source fork of Redis (same clients); version `8-alpine` or `9-alpine`; password; append-only persistence | `redis://:…@host:6379` |
| **Elasticsearch** | search engine, one node; version `9.2.3` (full versions only); password of the `elastic` user; plain HTTP. **Set a memory limit** (1 GB or more): without one it takes half of the server's memory | `http://elastic:…@host:9200` |
| **SQL Server** | Microsoft SQL Server; **x86_64 servers only**; deploying it accepts Microsoft's license terms; edition **Express** (free for production, 10 GB per database) or **Developer** (development only); SA password of 8+ characters from three of upper case, lower case, digits, symbols | `sqlserver://sa:…@host:1433` |
| **RabbitMQ** | message broker with its web UI; version `4.3-management` or `4.2-management`; user (default `app`) and password (read on the first start only: change it later in the UI); optional ports: AMQP (5672) and the management UI (15672), or a domain for the UI | `amqp://app:…@host:5672` |
| **Meilisearch** | search engine for applications, production mode; version `v1.60` or `v1.59`; master key (at least 16 characters): create search and admin keys with it (`GET /keys`) and give those to applications; optional port 7700 | `http://host:7700` |
| **ObjectStore** | S3-compatible object storage with an admin UI ([walkthrough](walkthroughs/objectstore-docker.md)); root access key (default `admin`) and secret key (generated: reveal it to sign in); master key (generated, or paste `openssl rand -base64 32`): **keep it**, another key cannot read the access keys you create; optional public S3 URL; secure cookies once the admin UI is behind HTTPS; optional ports: S3 (9000) and the admin UI (9001), or domains | `http://host:9000` (S3) |

The data lives in the Docker volume `<name>_data` and survives an uninstall.

Tools and apps (category **Application**) work the same way. They join the server's shared network, so they reach the
databases (and the other apps) by their **app name**, e.g. a PostgreSQL app named `postgres` is `postgres:5432` from
pgAdmin. Reach them through a domain (Domains tab: it points at the app's web port by default) or the optional host
port:

| Template | Fields | Notes |
|---|---|---|
| **pgAdmin** | version; login email and password (read on the first start only; change them in pgAdmin later) | Add a server with the PostgreSQL app's name as host, port 5432 |
| **CloudBeaver** | version; administrator and password (created on the first start, so the setup page is never open to others) | One web UI for PostgreSQL, MySQL, MariaDB, SQL Server, ClickHouse… |
| **Redis Insight** | version; encryption key (encrypts the connection passwords it saves; keep it) | **No login**: leave the port empty and use it only behind a firewall or VPN. Add a database with the Redis / Valkey / Dragonfly app's name as host, port 6379 |
| **Uptime Kuma** | version `2` or `1` | **Whoever opens it first creates the administrator**: open it right after the first apply, before adding a public domain |
| **WordPress** | version (`7.1`, `7`, `6.9`); database password and root password (generated) | Two containers: WordPress and **its own MariaDB**. **Whoever opens it first runs the installer and creates the administrator**: do it right after the first apply, before adding a public domain. Themes, plugins and uploads live in the volume `<name>_data` |
| **NocoBase** | version; administrator email and password (password generated: reveal it to sign in); timezone; app key and database password (generated) | A no-code / low-code platform for business apps. Two containers: NocoBase and **its own PostgreSQL**. The first start installs it (a minute or two) and creates the administrator from the email and password; change the password in NocoBase afterwards |
| **Grist (SQLite)** | version; administrator email; public URL; boot key and session secret (generated); formula sandbox (`gvisor`, or `pyodide` when formulas fail) | A relational spreadsheet, lite setup: one container with SQLite, no PostgreSQL or Redis, so **no webhooks or notifications**. **No sign-in until you configure it**: right after the first apply, reveal the boot key, open `/admin`, choose **Sign in with boot key** and set up authentication before adding a public domain. Documents live in the volume `<project>_data` |
| **Appsmith** | version | Low-code internal tools and admin panels. One container with its database built in (no separate PostgreSQL or Redis); everything lives in the volume `<project>_stacks`. Needs about **2 GB of memory** (4 GB recommended). **Whoever opens it first creates the administrator**: do that right after the first apply, before adding a public domain |
| **Databasus** | version | Scheduled backups of PostgreSQL (point-in-time recovery), MySQL, MariaDB and MongoDB to local disk, S3-compatible storage, Azure or FTP / SFTP, with notifications. One container; its state (and local backups) in the volume `<project>_data`. It reaches your other applications' databases by their application name (e.g. host `postgres`, port 5432) without publishing them. **Whoever signs up first administers it**: do that right after the first apply, before adding a public domain |
| **ntfy** | version; public URL; access without sign-in (default **deny-all**); timezone | Push notifications to phones and browsers with a plain HTTP call (`curl -d "Backup done" https://ntfy.example.com/backups`). **Closed by default**: after the first apply, open the **Exec** tab and run `ntfy user add --role=admin <name>` (it asks for the password), then sign in on the web app or the phone app. Set the public URL once a domain exists (the iOS app needs it) and apply. Attachments are off |
| **Prometheus** | version; scrape targets (`host:port` list, e.g. `my-api:8080,node-exporter:9100`); scrape interval (default `30s`); retention (default `15d`) | Collects metrics: every interval it calls `/metrics` on itself and on each target and keeps the numbers (its own storage in the volume `<project>_data`, no database). Targets are other apps by their **app name** on the shared network; an app must expose `/metrics` itself (or through an exporter). To change the targets, edit them and apply. **No login**: leave the port empty and read it from Grafana |
| **Grafana** | version; administrator user and password (password generated: reveal it to sign in; read on the first start only); Prometheus URL and Loki URL (optional); public URL | Dashboards and alerts. One container, its own SQLite in the volume `<project>_data`. With a **Prometheus URL** such as `http://prometheus:9090` (the Prometheus app's name) it gets a **Prometheus** data source on every start (a **Loki URL** such as `http://loki:3100` adds a **Loki** one); without one, add data sources in Grafana. Set the public URL once a domain exists and apply |
| **Node exporter** | version | The server's CPU, memory, disk and load for Prometheus (`node-exporter:9100` as a scrape target). Reads the host's `/proc`, `/sys` and file systems read-only. One per Docker host. **No login**: no port, no domain |
| **Loki** | version; retention (default `15d`) | Keeps logs for Grafana (`http://loki:3100`), sent by Alloy. **No API at `/`** (a browser shows 404). **No login**: no port, no domain |
| **Alloy (logs)** | version; Loki URL (default `http://loki:3100`); host label | Sends the logs of every container on the host to Loki, labelled `container`, `compose_project`, `compose_service` and `host`; reads Docker's log files read-only (no Docker socket). One per Docker host |
| **Gitea** | version; administrator user, email and password (password generated: reveal it to sign in; set on the first start only); public URL; SSH host port (optional); database password (generated; only letters, digits and `. _ ~ -`) | A self-hosted Git server: repositories, pull requests, issues, wiki and packages. Two containers: Gitea and **its own PostgreSQL**. The administrator is created from the form, so nobody else can claim it; **sign-up is off** (add users under Site administration, or turn sign-up on there). After the first apply: add a domain (it points at Gitea, port 3000), put `https://<domain>` in **Public URL** and apply again. **Clone over SSH** needs an **SSH host port** (e.g. `2222`, open it in the server's firewall): clone URLs become `ssh://git@<domain>:2222/owner/repo.git`; empty = HTTPS clone only. Repositories in the volume `<project>_data`. CI runners (Gitea Actions) are not included |
| **Keycloak** | version; administrator user and password (password generated: reveal it to sign in; set on the first start only; no `$`); public URL; Java heap (default 768 MiB: the container needs about 300 MB more; raise it for many users or realms); database password (generated; only letters, digits and `. _ ~ -`) | Single sign-on for your apps (OpenID Connect, SAML), users, groups, social and LDAP login. Two containers: Keycloak and **its own PostgreSQL**; the first start takes a minute. After the first apply: add a domain (it points at Keycloak, port 8080), put `https://<domain>` in **Public URL** and apply again: it becomes the issuer of every token, so set it before connecting apps. Sign in to the admin console with the administrator; Keycloak marks it **temporary** and suggests creating a permanent administrator in the master realm. The admin console refuses plain HTTP from a public address, so use a domain, not the host port |
| **phpMyAdmin** | version; default server (optional: the MySQL or MariaDB app's name); upload limit (default 64 MiB) | The web admin UI of MySQL and MariaDB. **No login of its own**: sign in with a database user of the server, e.g. `root` and the root password of a MySQL app named `mysql` (type `mysql` as server, or leave it empty when it is the default server) |
| **Ghost** | version; public URL (required, `http://localhost:2368` until you add a domain); database password and root password (generated) | Blogs and newsletters. Two containers: Ghost and **its own MySQL**. **Whoever opens `/ghost` first creates the owner**: do that right after the first apply. Add a domain (it points at Ghost, port 2368), put `https://<domain>` in **Public URL** and apply again: Ghost writes it into every link and redirects to it. Email (newsletters, invites) needs mail settings, not part of the template |
| **Directus** | version; administrator email and password (password generated: reveal it to sign in; set on the first start only); token secret (generated); public URL (optional); database password (generated) | An admin app and a REST / GraphQL API over your data. Two containers: Directus and **its own PostgreSQL**. Sign in with the administrator; set **Public URL** once you have a domain (links, emails, SSO). Read the Directus license before offering it to others commercially |
| **Healthchecks** | version; public URL (required, `http://localhost:8000` until you add a domain); administrator email and password (password generated: reveal it to sign in); secret key (generated) | Cron job monitoring: each job calls its ping URL when it runs, a job that stays silent raises an alert (ntfy, webhooks, Telegram…). Sign-up is closed: sign in with the administrator (by password; sign-in links and email alerts need mail settings, not part of the template). Set **Public URL** to the domain: it is written into every ping URL |
| **Metabase** | version; Java heap (default 1024 MiB: the container needs about 250 MB more); encryption key (generated: **never change it**); database password (generated) | Questions, charts and dashboards over your databases. Two containers: Metabase and **its own PostgreSQL** (Metabase's own data). The first start takes a minute or two. **Whoever opens it first creates the administrator**: open it right after the first apply. Add your databases in Metabase by their app name (e.g. `postgres`, port 5432) |
| **Vaultwarden** | version; public URL (`https://…`, optional until you add a domain); open sign-up (`true` / `false`) | A password manager server for the Bitwarden apps (phone, browser, desktop). **Needs a domain with HTTPS**: the web vault refuses plain HTTP. Create your accounts while sign-up is `true`, then set it to `false` and apply. Back up the volume `<project>_data`: it holds every vault |
| **Docker Registry** | version; username (default `registry`); password (generated: reveal it for `docker login`) | A private image registry. Two containers: the registry and a small helper that writes its login file. Add a domain with HTTPS (Docker pushes only to HTTPS registries), then `docker login <domain>` and `docker push <domain>/team/app:1`. Deleting a tag frees space only after `registry garbage-collect /etc/distribution/config.yml` in the Exec tab |
| **Cloudflare Tunnel** | version; tunnel token (**required**: paste the `eyJ…` token from the tunnel's install command in the Cloudflare dashboard, or pick a workspace secret such as `${{ secrets.CLOUDFLARE_TUNNEL_TOKEN }}`; never generated) | Publishes this server's apps on your domains **without opening a port**: the connector dials out to Cloudflare. The tunnel is **managed in the Cloudflare dashboard**: add each public hostname there (Zero Trust → Networks → Tunnels → the tunnel → Public Hostname) and point it at an app by its **app name** on the shared network, e.g. `http://grafana:3000` (a compose app declares `timeops-network`, see below). No port and no domain for this app: its web port (2000) is only cloudflared's metrics and diagnostics (`<app name>:2000` as a Prometheus target), readable by the other apps on the server's shared network but never published. The token is stored encrypted; refresh it in Cloudflare if it ever leaked |
| **Teable** | version; public URL (required, `http://localhost:3000` until you add a domain); timezone; secret key, sandbox secret, database password and Redis password (generated; the passwords only letters, digits and `. _ ~ -`) | A no-code database with a spreadsheet interface. Three containers: Teable, **its own PostgreSQL and its own Redis**. **Keep the secret key**: it encrypts the credentials Teable stores. Create your account on the sign-up page right after the first apply, before adding a public domain; change the public URL to the domain when you add one, then apply |
| **Umami** | version; app secret and database password (generated; the password only letters, digits and `. _ ~ -`) | Web analytics. Two containers: Umami and **its own PostgreSQL**. **First sign-in is `admin` / `umami`: change the password right after the first apply**, before adding a public domain |
| **NocoDB** | version; public URL; JWT secret and database password (generated; the password only letters, digits and `. _ ~ -`) | A spreadsheet interface, like Airtable. Two containers: NocoDB and **its own PostgreSQL**. Add other apps' databases as data sources by app name (e.g. host `postgres`, port 5432). **Whoever opens it first creates the super admin**: do it right after the first apply |
| **n8n** | version; public URL; secure cookie; timezone; encryption key, database password and runner token (generated) | Three containers: n8n, its task runners and **its own PostgreSQL**. After the first apply: add a domain (it points at n8n, port 5678), put `https://<domain>` in **Public URL**, apply again. **Keep the encryption key**: n8n's saved credentials cannot be read with another one. A resource limit applies to each of the three containers |

### Connect an app to a database

Every Docker host has a shared network, `timeops-network`, that TimeOps creates when it is missing (when the host is
added or checked, and before every plan and apply) and never removes. A database installed from a template joins it on
every apply **under the app's name**: an app called `pg` is reachable as `pg:5432` from any other app on the same host,
whether that app was installed before or after it. Nothing to configure.

- **Another template app** (later templates): it finds the database by that name.
- **Your own compose file**: add the network to the service that needs the database and declare it external. The
  database's **Connection** card copies these lines (**Copy compose snippet**) with the URL filled in:

  ```yaml
  services:
    web:
      networks: [default, timeops]
      environment:
        DATABASE_URL: "postgres://postgres:${{ secrets.DB_PASSWORD }}@pg:5432/app"
  networks:
    timeops:
      external: true
      name: timeops-network
  ```

- **Name your services so they do not clash.** A service of your compose file on `timeops-network` answers to its
  service name there too, for every app on the host: prefer `n8n-web` to `web` or `db`, and reach databases by their app
  name, never by `db`.

A database deployed before this network existed, or recreated by hand on the server, shows **Not on the shared network:
apply to join it** on its Connection card: apply it once.

### Resource limits

A template app can be capped under **Resource limits** (in the form, and on the app's **Configuration** tab):

- **Memory limit** (MB or GB): a container that needs more is killed by the system (out of memory) and restarted.
  PostgreSQL, MySQL, MariaDB and MongoDB need at least 256 MB; Redis needs room for all its data; Dragonfly needs more
  than 256 MB per CPU core; ClickHouse and Elasticsearch 1 GB or more; SQL Server about 2 GB for real work.
- **CPU limit** (cores, e.g. `0.5` or `2`): the container never uses more; a low limit only slows it down.

**Advanced** (empty = Docker's default):

- **Memory reservation** (MB): a soft limit. When the server runs short of memory, the container is pushed back down
  to it; it is not memory set aside for the container.
- **Swap**: disk used as extra memory on top of the memory limit: Docker default, no swap, up to an amount, or
  unlimited. Needs a memory limit, and the server must have swap.
- **CPU shares**: priority when the CPU is fully busy, relative to other containers (default 1024: 512 gets half as
  much).
- **CPU set**: the cores the container may use (`0-1`, `0,2`). A core the server does not have makes the apply fail.

Empty = no limit. A changed limit takes effect on the next apply, which restarts the container (the plan shows
**recreate**). A compose app sets its own limits in its file:

```yaml
services:
  web:
    deploy:
      resources:
        limits:
          memory: 512m
          cpus: "0.5"
```

A template app is changed on its **Configuration** tab (the same form; a password left empty is kept, a new value replaces
it, `${{ secrets.NAME }}` switches to that secret), never by editing its compose file, which is shown read-only. Apply
after saving. PostgreSQL sets the password only when it creates the data directory: changing it later needs
`ALTER USER` in the database too. Deleting the app deletes a stored password; a workspace secret stays.

## 4. Plan, apply, uninstall

A new app's form ends with three buttons. **Create & apply** (the main one) saves the app and deploys it right away; in a
**protected** environment it asks for the environment's name first, and Cancel creates nothing. **Create & plan** saves
it and shows what an apply would do. **Create draft** only saves it. If the run cannot start (the host is busy with
another one), the app is saved all the same: start **Apply** on its page.

- **Plan** checks the file on the server and shows what an apply would do, container by container: **create**,
  **recreate** (the service restarts: a short interruption), **start**, **remove** (a service no longer in the file) or
  **unchanged**, and the images to pull. Nothing changes. **Apply this plan** on the plan's page applies exactly that
  file.
- **Apply** shows the same changes first, then writes the file, pulls the images and starts the services (`docker compose up -d --remove-orphans
  --wait`). Services removed from the file are stopped. The run fails if a service does not start in time.
- **An image that is only on the server** (made by a [build](builds.md) on the same Docker host, or loaded by hand) cannot
  be pulled from a registry: the apply uses it as it is and says so in the log (`Image … is on this host only`). Use the
  tag the build shows, e.g. `image: welcome-to-docker:68c1b9f87c41`, or a tag you add on Docker host → Images (`:prod`);
  no `pull_policy` needed. An image that is neither on a registry nor on the server fails the apply with its name.
- **Uninstall** runs `docker compose down`: the containers stop and are removed. **Volumes and the project directory
  are kept**; remove them on the server when you no longer need the data.

Every run has its steps and a live log, like application runs. **One run at a time per Docker host:** start Plan, Apply
or Uninstall on several apps and the ones after the first wait as **Queued**, then run one after the other in the order
you started them. Cancelling the running one starts the next; cancelling a queued one skips it; a failed run does not
stop the others. Runs also wait while a provisioning run works on the same server.

TimeOps never takes over a compose project it did not start: if a project with the same name already runs on the
server from another file, the run fails. Rename the app, or stop that project first.

Every app gets its own Docker network, and Docker's default address ranges hold only about 30 networks per server.
When they are used up, an apply fails with **"Docker on the host has no free address range for a new network"**. Plan
cannot see it: it does not create networks. To fix it, on the server:

- remove networks no container uses: `docker network prune`, then apply again; or
- give Docker smaller ranges, which lasts: run the **`docker` provisioning profile** again (it adds
  `default-address-pools` to `/etc/docker/daemon.json`; input `address_pool`, default `10.200.0.0/16` = 256 networks),
  then restart Docker (`systemctl restart docker`: the containers restart). Servers that get Docker from that profile
  have the ranges from the start.

## The app page

The header shows the app's state: **Error** when its last run failed, else from its containers **Running** (all up),
**Degraded** (some up), **Stopped** (none up) or **Not deployed**; **changes not applied** when the configuration was
saved after the last apply (apply to put it on the server). Then **Apply**, **Plan**, **Start** (when nothing runs) or
**Restart** and **Stop**, **Uninstall** and **Delete**. Start, Stop and Restart act on the app's containers in dependency
order (a database before the app using it) and keep the same containers: saved changes need **Apply**. A stopped app
stays stopped, also after the server reboots, until Start or Apply. When
the Docker host is busy with another run, **Inspect active run** shows that run (and lets you cancel it).

**Project** (next to the host) is the app's name on the server: the name plus a random suffix, e.g. `shop-3f9a2k`. Its
containers are `<project>-<service>-1` and its volumes `<project>_<volume>`; the copy button helps to find them with
`docker ps` or `docker volume ls`. Other apps still reach it by its name (`shop`). The suffix means a new app never
starts on the volumes of a deleted app with the same name (a database there would keep its old password).

**Delete** asks you to type the app's name. When its containers still run on the server (also after a failed first
apply), **Uninstall first** is ticked: the button becomes **Uninstall and delete**, TimeOps runs an uninstall (you can
follow it in **Runs**) and removes the app once it succeeded. If the uninstall fails or takes too long, nothing is
deleted: read its log and delete again. Untick it to **Forget** the app instead (its containers keep running). Tick
**Also delete its volumes** to remove its data too; by default the volumes stay on the server (they show in the
server's **Volumes** page and can be deleted there later). The delete stops, and the app stays, when a volume is still
in use or the server cannot be reached.

**Uninstall** also shows for an app that was never applied successfully but left containers on the server.

### Environment

The new app form and **Configuration** have an **Environment** field ([environments](environments.md)). Its last
item, **New environment…**, opens the environment dialog; the environment you create is selected at once. Its Docker host's rules fill it in (Default) or limit the choice (Only). The app shows the
environment's badge in its header and in the apps list, which can filter by it. In a **protected** environment,
**Apply**, **Create & apply**, **Uninstall**, **Uninstall and delete** and **Apply this plan** ask you to type the environment's name;
**Plan**, **Start**, **Stop** and **Restart** do not.

Below it, the tabs:

- **Overview** (opens first): the app's resources as a **Topology** graph or a **Tree view**, filling the window.
  CPU and memory are read live every 15 seconds while the tab is open (100 % CPU = one full CPU; memory without the
  file cache); the app's card shows the total. **Stats unavailable** appears next to the filter when the server cannot
  be reached. **Refresh** reads the containers again.
  - **Topology** (the default) draws the app from left to right: the app, its compose services (a scaled service shows
    `2/2`: running / all), their containers, then the networks and volumes each container uses (one used by several
    containers is linked to each of them) and the domains of each service. Each card shows a health icon; a running
    container shows its CPU and memory, a stopped one its exit code. **Auto layout**, the zoom buttons and the zoom
    percentage (fit to the window) are at the top left; drag a card to move it, and `-` / `+` on its edge hides or shows
    what is under it. Type in **Filter resources** to dim everything that does not match (name, kind or image).
  - Click a card (any but the app's) to open a wide panel on it:
    - **Container**: health, state, image, when it started or stopped and its exit code, restarts and restart policy, CPU
      and memory with their limits, ports, networks with the container's address, mounts and labels. A value shown as
      `—` is not known: press **Refresh**. Its **Logs** tab reads the log right there; its **Shell** tab (running
      containers) opens a shell when you press **Connect**. Environment variables are never shown: they may hold passwords.
    - **Service**: total CPU and memory, its containers and domains (click one to go to it), and **Logs** (pick the
      container when there are several).
    - **Domain**: its link, where it leads, and the state of its route, DNS and certificate, with the error and what to do.
    - **Volume**: driver, path on the server and the containers mounting it; **Measure size** reads its size (slow on
      large volumes).
    - **Network**: driver, subnets and the containers attached with their addresses.
  - **Tree view** lists the same resources nested, with **Logs** and **Shell** on each container and **Logs** on each service. The page remembers
    the view in its address.
  - Starting, stopping and restarting stay on the Containers tab.
- **Containers**: the containers seen after the last run, with their image, state, ports (`5433→5432` = published on
  the server's port 5433; `5432` alone = only reachable from containers of the same app) and status. TimeOps reads them again
  every 5 minutes in the background (and after every run); press **Refresh** to read them now. The list shows how old
  the last read is, and **unknown** when the server could not be reached. **Logs** on a container row opens the Logs tab on it. Template apps also show a **Connection** card: the address inside the app (`db:5432`), the address for **other
  apps** on the host (`<app name>:5432` on `timeops-network`, see "Connect an app to a database"), the address from
  outside when the port is published (the server's address and the host port), the user and database, the password
  (eye / copy, recorded in the audit log; a workspace secret is only named), a ready-made URL and **Copy compose
  snippet**.
- **Domains**: the web addresses of the app (see "Domains" below).
- **Logs**: pick a container (service) in the list to read its last lines: stdout and stderr together, refreshed every 10
  seconds while Live (a stopped container's log can still be read). Filter, timestamps, wrap and download are in the
  toolbar. Nothing is stored.
- **Exec**: pick a running container and press **Connect** for a shell in it (bash when the image has it, else sh): vim,
  top and Ctrl+C work like in a terminal. Disconnect, changing the container or leaving the page closes it, and anything
  still running in that shell is stopped. Opening a shell is recorded in the audit log; what you type is not.
- **Configuration**: the template form or the compose file, the start timeout and the variable group. **Save
  configuration** stores them; apply to change the server.
- **Runs**: the run history; select a run to see its steps, changes and live log next to it (**Open** shows the full run
  page). Starting a plan or an apply opens this tab on the new run.

## Domains

A Docker host serves web apps on its own domains through one **proxy** (Traefik) on ports 80 and 443. How it works
behind the scenes: `docs/proxy.md`.

1. **Install the proxy once per host**: on **Docker hosts**, open the row menu (⋯) and choose **Install proxy**. Check the public
   IPv4: it is filled in from the server's address when that is an IP (change it when DNS must point elsewhere, e.g.
   behind NAT), **Detect from the host** asks the server, and left empty it is detected on install. Add optionally an email for Let's Encrypt; tick **Staging
   certificates** while testing. TimeOps checks that ports 80 / 443 are free, then creates the app `timeops-proxy` and
   applies it (you land on its run). It appears in the Docker apps list; uninstall it there to stop it. When the proxy
   shows **stopped** or **unhealthy** (its container was removed, or the server was reinstalled), **Proxy settings** in the
   row menu offers **Apply proxy**: an ordinary apply run that writes its files and starts Traefik again (domains
   are down while it restarts). Apply the proxy before the apps with domains.
2. **Add a domain** in the app's **Domains** tab: the hostname (`shop.example.com`), the compose service and its
   container port (empty = the template's port or the first port seen), an optional path (`/api`, with **Strip the
   path**), HTTPS (on by default: a Let's Encrypt certificate and HTTP → HTTPS), or **redirect** to another domain of
   the app (`www.shop.example.com` → `shop.example.com`).
3. **Create the DNS record**: **DNS records** lists the A / AAAA records still missing, with a zone snippet to copy.
   The DNS column says whether public DNS already points to the host (`DNS ok`), elsewhere, nowhere, or is behind a
   CDN proxy (cannot be checked). It is only a warning: the domain is saved anyway. **Recheck** looks again.
   Let's Encrypt can issue the certificate only once DNS points to the host.

A domain takes effect within seconds, without a run and without restarting the app: the Route column goes from
**syncing** to **active**. It shows **waiting for proxy** when the host has no running proxy, **inactive** while the app
is not deployed (apply it), and **failed** with the reason (for example, the service has no running container).
**Sync routes** writes them again. Uninstalling the app removes its routes; they come back on the next apply.

**Base domains** save a DNS record per app: create one wildcard record `*.apps.example.com` (A / AAAA) to the host's
public address at your DNS provider, then add `apps.example.com` under **Infrastructure → Domains → Base domains** for that
Docker host (Check DNS tells you when the wildcard answers). The Add domain dialog then offers a name plus
`.apps.example.com`; choose **Custom domain** to type any hostname. A host can have several base domains; the
**default** one is offered first. Each name still gets its own certificate. Deleting a base domain keeps the domains
already made from it.

**Add domain** starts with the app's name under the host's default base domain (`shop.apps.example.com`, HTTPS on) and
the app's main service (its web interface): save it as is, or change any field first. **Generate test domain** makes
`shop-abc123.203-0-113-10.sslip.io` from the host's public IPv4 in one click: it works without any DNS setup, over HTTP
only, next to a real domain or before you have one. A hostname + path can be used once per Docker host; the same hostname on another host is
allowed with a warning (DNS can point to one place only). An app has at most 20 domains.

The **Certificate** column shows what the proxy serves for each HTTPS domain: **pending** (Let's Encrypt has not
issued it yet, usually under a minute once DNS points here), **issued** (with the days left; amber within 14 days),
**staging** (test certificates browsers do not trust), **failed** (click it: the CA's error and what to do, e.g. open
port 80 or turn off a CDN proxy) or **not checked** (the host could not be reached; the last status stays). TimeOps
checks again after each change, on **Recheck**, and in the background. **Infrastructure → Domains** lists every domain of
the workspace with its certificate, and filters the ones expiring soon.

Certificates renew by themselves: the proxy asks Let's Encrypt for a new one 30 days before the current one ends and
tries again every day if that fails, while it keeps serving the current one. When a renewal is a few days late, the
badge turns amber with **renewal overdue**; click it to see the proxy's error and what to fix (usually DNS moved, port
80 closed, a CDN proxy, or a CAA record). Once fixed, the next daily retry renews it; nothing else to do. The filter
**Renewal overdue** on Infrastructure → Domains lists every such certificate.

**HSTS** (edit a domain → "Tell browsers to always use HTTPS"): once the certificate is issued, browsers that visited
the site use HTTPS only for a year, even when someone types `http://`. Leave it off while testing: a browser that saw
it refuses a broken or staging certificate, and keeps HTTPS for a year even if you turn HTTPS off.

To move from staging to real certificates (or back): **Docker hosts → proxy Settings → Switch to production**. The
proxy restarts and every HTTPS domain of that host gets a new certificate within a minute or two.

## TimeOps on a domain

When TimeOps itself runs on one of your Docker hosts (installed with `install.sh`), that host's proxy can serve it on
a domain with HTTPS instead of `http://<ip>:8080`:

1. Add the server TimeOps runs on (**Servers → Add server**), add it as a Docker host and install its proxy.
2. Create the DNS record of the domain (A / AAAA to the server), or use a base domain of that host.
3. **Settings → Instance domain** (system admins): pick the proxy, type the domain, keep HTTPS on, **Add domain**.

TimeOps checks that it runs on that host, then the proxy routes the domain within seconds; the certificate follows like
for any domain. TimeOps does not appear in the Docker apps list (it is a system application named `timeops`, a name
you cannot use for your own apps), but its domain shows under Infrastructure → Domains. **Remove** in the same card stops
routing the domain; TimeOps keeps running and stays reachable on its port.

Once you can sign in on the domain, [close port 8080](server/install.md#close-the-port). Open it again before you remove
the domain.

## Docker host pages

Click a host's name on **Docker hosts** to open its own menu, for people who know Docker:

- **Overview** (the first page): the disk holding Docker's data (used by Docker, used by the rest, free; from the
  server's latest monitoring sample, amber from 80 %, red from 90 %), what Docker takes by kind (images, containers,
  volumes, build cache) and how much removing the unused would free, and the daemon's facts (version, OS, storage
  driver, data directory, address pools). Clean up from here: **Remove unused** images, **Prune** the build cache (the
  next build starts without cache), **Remove unused networks**. Volumes are not measured until you click **Measure**
  (it can take minutes on large volumes) and are deleted one by one on the Volumes page, because they hold data.
- **Containers**: every container of the server, not only TimeOps' apps, with who manages it (an app, the proxy,
  TimeOps, another compose project, or nothing). Start, stop, restart or delete any of them; the confirmation says what
  happens (an app shows Degraded until its next apply; stopping the proxy stops every domain of the host). **TimeOps'
  own container cannot be changed from here.** Live reads the server every 15 seconds. Click a container's name (or
  **Logs** / **Exec** in its row menu) to open its page:
  - **Overview**: image, state and exit code, health, restart policy, memory and CPU limits, ports, mounts, networks
    (with its address on each) and labels. **Environment variables and the command line are never shown**, because
    they may hold passwords: open **Exec** and run `env` when you need them.
  - **Logs**: the container's log, live while it runs.
  - **Exec**: a shell in the container (bash, else sh), opened only when you click **Connect**.
  - Start, Restart, Stop and Delete, with the same confirmations as the list.
- **Images**: every image with the containers using it. Delete one no container uses, or **Remove unused images** to
  free disk space (apps pull what they need again on their next apply).
- **Volumes**: every volume of the server with who manages it, the same table, backup guide and delete as an app's
  Volumes tab.
- **Networks**: every network with its driver, subnet, who manages it (an app's compose network, TimeOps' shared
  network `timeops-network`, or Docker's built-in `bridge` / `host` / `none`) and the containers on it with their
  addresses. Useful when an app cannot reach another, or a domain does not answer: the proxy must share a network with
  the app it routes to.
  - A network no container uses (running or stopped) is **Unused**: delete it from its row menu, or click **Remove
    unused networks**. An app's network comes back on its next apply. Docker's and TimeOps' own networks are never
    deleted, and nothing is deleted while an app is being applied on the host.
  - **Address pools** under the title: how many networks Docker can still create. Each network takes a subnet; with
    Docker's built-in pools a server holds about 30, and then applying a new app fails. Remove unused networks, or run
    the **docker** profile with its `address_pool` input on the server (256 networks).

## Volumes

The **Volumes** tab lists where the app keeps its data, read from the server when you open it:

- **Named volumes**: Docker volumes named `<app name>_<volume>` (e.g. `n8n_data`), the **service** that mounts each and
  the path in its container (a kept volume shows "Not mounted" and its compose name), and when it was created. **Show sizes** measures them (slow on large volumes). Uninstalling keeps them; an app created again **with
  the same name** uses them again (with the old passwords and keys).
- **Bind mounts** (compose apps that mount a host directory, e.g. `./html`): the path on the server. TimeOps never deletes
  them.
- **Backup…** (row menu ⋮): the commands to run yourself, each with a copy button: back up on the server (SSH; writes
  `<volume>-<date>.tgz`, every file of the volume compressed, owned by your login user, in the current directory), copy
  it to your computer (`scp`), and restore it (after an uninstall: empties the volume, then unpacks the archive with
  the files' owners). Scheduled backups and a backup history come later. Back up each volume of the app; for a database volume,
  uninstall the app first or use the database's own dump tool (`pg_dump`, `mysqldump`) so the copy is consistent.
- **Delete**: only once no container uses it (uninstall the app first; a container that still exists, even stopped,
  keeps its volumes). Type the volume's name to confirm; the data cannot be recovered. TimeOps' own volume (its
  database) cannot be deleted.

## Delete

Uninstall first, then delete. Deleting a deployed app is possible ("Forget"): TimeOps forgets it and the containers
keep running on the server.

## Secrets

Keep passwords out of the compose file: put them in **Secrets** and reference them as `${{ secrets.NAME }}` in any
value (**Insert secret** above the editor writes the reference):

```yaml
services:
  db:
    image: postgres:17
    environment:
      POSTGRES_PASSWORD: ${{ secrets.DB_PASSWORD }}
```

- In a one-line mapping (`environment: { … }`) quote the reference: `{ DB_PASSWORD: "${{ secrets.DB_PASSWORD }}" }`.
  Unquoted, its `{` and `}` end the mapping and the file is not valid YAML.
- **Variable group**: references resolve from `default` (shared by every application), or from a group you pick, then
  `default`. Compose apps pick it in the Variable group field (or at the top of the **Insert
  secret** dialog); template apps pick it in the dialog, next to the secret inputs, and the field only shows it. Groups with scopes (cluster, namespace, environment) cannot be used by Docker apps yet.
- On every plan and apply TimeOps reads the current values. Apply writes them to
  `~/.timeops/docker/<name>/.timeops.env` on the server, in plain text that only the login user (and root) can read;
  the compose file there holds `${TIMEOPS_SECRET_DB_PASSWORD}`, never the value. Uninstall deletes that file.
- The run page lists the secrets and versions a run used; values never appear in the log.
- A value cannot contain a carriage return (Windows line ending): the run stops and says which secret.
- After changing a secret, apply the app again to use the new value.

Configuration that is not secret (an address, a log level) goes in a variable: `${{ vars.NAME }}`, see
[Variables](variables.md).

## Not yet

Scheduled volume backups and restore, variable groups with scopes for Docker hosts, "save and apply" from the Secrets page, more templates, variable groups scoped to an environment, compose files from a Git repository, Docker Swarm and image builds come later. For domains: a shared app domain per host
(`*.apps.example.com`), DNS records created through a DNS provider, wildcard certificates and your own (bought) certificates come later.
