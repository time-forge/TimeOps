# Docker database templates: MariaDB, Dragonfly, ClickHouse, Qdrant, Chroma, Valkey, Elasticsearch, SQL Server

Status: built (2026-12-08), in two batches (the second: "Second batch" below). Builds on `2026-12-04-docker-templates-design.md` and `2026-12-08-docker-resource-limits-design.md`.

## Problem

The built-in templates cover PostgreSQL, MySQL, Redis and MongoDB. Users also ask for MariaDB (the MySQL fork most
distributions ship), a faster Redis-compatible store, and an analytics database.

## Decisions

| Topic | Decision | Why |
|---|---|---|
| Which | **MariaDB, Dragonfly, ClickHouse**. No KeyDB | KeyDB has had no release since 2023; Dragonfly covers "Redis, faster" |
| Shape | One YAML file each in `Features/Docker/Templates/`, the same rules as the existing ones: official image, a version input (suggestions + any tag), passwords as secret inputs (generated, stored encrypted, or `${{ secrets.NAME }}`), a named volume, a health check, capped logs, an optional host port | Nothing new in the engine, the parser or the Api |
| Passwords | Only through environment variables (the env file on the host), never on a command line or in the compose file; health checks read them from the environment | Same rule as the existing templates: `docker inspect` / `ps` never show a password on a command line |
| Logos | `icon: mariadb`, `dragonfly`, `clickhouse` (`public/icons/db/<icon>.svg`); logos in brand colours | The UI has a light and a dark theme: a white or light grey logo disappears on one of them |

## Templates

### MariaDB (`mariadb`)

| | |
|---|---|
| Image | `mariadb:<version>`, suggestions `11.8` (default, LTS), `11.4` (LTS) |
| Inputs | version, database (`app`), user (`app`, not `root`), password, root password, host port |
| Environment | `MARIADB_DATABASE`, `MARIADB_USER`, `MARIADB_PASSWORD`, `MARIADB_ROOT_PASSWORD` |
| Volume | `data:/var/lib/mysql` |
| Health | `healthcheck.sh --connect --innodb_initialized` (ships with the image; logs in as its own `healthcheck` user from a file in the data directory) |
| Connection | service `db`, port 3306, `mysql://{user}:{password}@{host}:{port}/{database}` |

Unlike the mysql image, the mariadb entrypoint escapes values in its SQL, so passwords need no pattern: a password with
`' \ " $` logged in as user and root (tested 2026-12-08, 11.8.10). Healthy within a 256 MB limit.

### Dragonfly (`dragonfly`)

| | |
|---|---|
| Image | `docker.dragonflydb.io/dragonflydb/dragonfly:<version>`, suggestion `v1.34.2` |
| Inputs | version, password, host port |
| Environment | `DFLY_requirepass` (Dragonfly reads any flag from `DFLY_<flag>`), `DFLY_dir=/data`, `DFLY_dbfilename=dump` (one file, no timestamp), `DFLY_snapshot_cron=*/5 * * * *` |
| Volume | `data:/data` |
| Health | `REDISCLI_AUTH="$DFLY_requirepass" redis-cli ping \| grep -q PONG` (the image's own check only sends PING with `nc`, which does not log in) |
| Other | `ulimits.memlock: -1` (the image's documented setting) |
| Connection | service `dragonfly`, port 6379, `redis://:{password}@{host}:{port}` |

Persistence: a snapshot every 5 minutes and on shutdown (Dragonfly has no append-only file); a key survived a restart
(tested). It sets `maxmemory` to 80% of the container's memory limit by itself.

**Memory per thread:** Dragonfly refuses to start with less than 256 MiB per thread, and runs one thread per core it
may use (the CPU limit, else every core of the host): 256 MB with 2 cores, and even 256 MB with 1 CPU, exited at start;
512 MB with 1 CPU ran. The template description and the user guide say so: with a memory limit, set a CPU limit too and
keep more than 256 MB per core.

### ClickHouse (`clickhouse`)

| | |
|---|---|
| Image | `clickhouse/clickhouse-server:<version>`, suggestions `25.8` (default, LTS), `25.3` (LTS) |
| Inputs | version, database (`app`), user (`app`, not `default`), password, host port (native, 9000), HTTP host port (8123) |
| Environment | `CLICKHOUSE_DB`, `CLICKHOUSE_USER`, `CLICKHOUSE_PASSWORD`, `CLICKHOUSE_DEFAULT_ACCESS_MANAGEMENT=1` |
| Volume | `data:/var/lib/clickhouse` |
| Health | `wget -O /dev/null http://127.0.0.1:8123/ping` (no login needed, like `pg_isready`) |
| Other | `ulimits.nofile: 262144` (ClickHouse's documented setting) |
| Connection | service `clickhouse`, port 9000, `clickhouse://{user}:{password}@{host}:{port}/{database}` (the native DSN; HTTP clients use 8123) |

The entrypoint writes the password into an XML file inside `CDATA`, so every character works except the sequence `]]>`
(refused by the input's pattern); the image removes the `default` user when a user is set. HTTP and native logins from
another container on the network worked (25.8.33). It idles at about 320 MB; 5 million rows inserted within a 512 MB
limit. The description suggests at least 1 GB for real queries.

## Second batch: Qdrant, Chroma, Valkey, Elasticsearch, SQL Server

Tested on a real x86_64 server (Ubuntu, Docker 29, 8 GB) on 2026-12-08 with a password holding `" $ \` and a space;
Qdrant, Chroma, Valkey and Elasticsearch also through the opt-in real-Docker test locally (arm64).

| Template | Image (suggestion) | Ports (all optional) | Password / key | Health | Connection |
|---|---|---|---|---|---|
| **Qdrant** (`qdrant`) | `qdrant/qdrant:v1.20.3` | 6333 HTTP + dashboard, 6334 gRPC | API key `QDRANT__SERVICE__API_KEY`: every call needs it (401 without, tested), `/readyz` does not | bash `/dev/tcp` GET `/readyz` (the image has bash, no curl or wget) | `http://{host}:6333`, key in the `api-key` header |
| **Chroma** (`chroma`) | `chromadb/chroma:1.5.9` (`latest` pointed at the older 1.4.4) | 8000 | **none**: Chroma 1.x ignores its auth settings (an unauthenticated list answered 200, tested) | bash `/dev/tcp` GET `/api/v2/heartbeat` | `http://{host}:8000` |
| **Valkey** (`valkey`) | `valkey/valkey:8-alpine` (`9-alpine`) | 6379 | written into a config file at start, like the Redis template | `valkey-cli ping` with `REDISCLI_AUTH` | `redis://:{password}@{host}:6379` |
| **Elasticsearch** (`elasticsearch`) | `docker.elastic.co/elasticsearch/elasticsearch:9.2.3` (full versions only) | 9200 (plain HTTP) | `ELASTIC_PASSWORD` for the `elastic` user (wrong password → 401) | HTTP answers 200 or 401 (no password on a command line) | `http://elastic:{password}@{host}:9200` |
| **SQL Server** (`sqlserver`) | `mcr.microsoft.com/mssql/server:2022-latest` | 1433 | `MSSQL_SA_PASSWORD` for `sa`, pattern = SQL Server's policy | `sqlcmd` with `SQLCMDPASSWORD` | `sqlserver://sa:{password}@{host}:1433` |
| **RabbitMQ** (`rabbitmq`) | `rabbitmq:4.3-management` (`4.2-management`) | 5672 AMQP, 15672 management UI (also the `web` section) | `RABBITMQ_DEFAULT_USER` / `_PASS`, first start only; `hostname: rabbitmq` fixed (data lives under the node name) | `rabbitmq-diagnostics -q ping` | `amqp://{user}:{password}@{host}:{port}` |
| **Meilisearch** (`meilisearch`) | `getmeili/meilisearch:v1.60` (`v1.59`) | 7700 | `MEILI_MASTER_KEY` (production mode, analytics off) | `curl /health` (no key) | `http://{host}:{port}`, key named |
| **ObjectStore** (`objectstore`, added 2026-12-11) | `ghcr.io/time-forge/objectstore:0.1.0-dev.9` (public; tags have no `v`) | 9000 S3 API, 9001 admin UI (the `web` section) | root access key pair `ObjectStore__S3__RootAccessKey` / `RootSecretKey`; master key written by the entrypoint to `/tmp/master.key` (600, no newline) for `ObjectStore__MasterKeyFile`: a generated key (32 letters and digits) is read as 32 raw bytes, a typed `openssl rand -base64 32` (44 characters) as Base64; `MASTER_KEY` unset before `exec`; public S3 URL, secure cookies | bash `/dev/tcp` on `/health/live` (no wget or curl) | `http://{host}:{port}`, user = access key, secret key named |

Decisions of this batch:

| Topic | Decision | Why |
|---|---|---|
| Chroma without authentication | The template keeps the **optional host port** (empty by default); its description and the template's say that anyone reaching the port can read and change everything | Publishing is the user's choice; the template informs, it does not decide for them |
| Elasticsearch memory | Single node, security on, TLS off; the description asks for a memory limit of 1 GB or more | Without a limit the JVM heap takes half of the host (4.3 GB used on the 8 GB server); with 1 GB the heap is 512 MB and it stays healthy (958 MB used). The server's `vm.max_map_count` (1048576 on current Ubuntu) already meets the 262144 it needs |
| SQL Server license and edition | `ACCEPT_EULA=Y` (deploying accepts Microsoft's terms, said in the description); an **Edition** select, `Express` (default: free for production, 10 GB per database) or `Developer` (free, not for production) | Express is the safe default to run real data on |
| SQL Server password | Pattern = SQL Server's policy (8+ characters from three of: upper, lower, digits, symbols). `DockerTemplateRenderer.Generate` now draws again until a value passes the input's own checks (at most 100 draws) | A weak password makes the container exit at start (exit 255, "not complex enough", tested); a random 32-character draw from letters and digits has no digit about 0.4% of the time |
| SQL Server on ARM | The description says "x86_64 servers only"; the real-Docker test skips it on other architectures | Microsoft publishes no arm64 image |

Measured idle memory: SQL Server 634 MB, Elasticsearch 958 MB of a 1 GB limit. The user guide's "about 2 GB for real work" for SQL Server is Microsoft's documented minimum, not a measurement.

## Logos

`public/icons/db/<icon>.svg`. MariaDB, Dragonfly, ClickHouse, Chroma, Elasticsearch: SVG files of the same source as the
data (recoloured where they were white or light grey, a `viewBox` added where missing). Qdrant: the source has only a
PNG, embedded in an SVG. Valkey: the Valkey mark taken out of a combined Redis + Valkey icon. SQL Server: devicon (MIT).

## Tests

- `BuiltInTemplates_RenderWithDefaults_AndDescribeAConnection`: every new name (service, port, category, icon; the
  connection names a password whenever the template has a secret input, so not for Chroma).
- `Template_StartsHealthy_AndLogsIn_OnRealDocker` (opt-in, `TIMEOPS_DOCKER_E2E=1`): every new template (SQL Server
  skipped off x86_64); the pattern password now has upper case, lower case, digits and symbols.
- `Generate_WithComplexityPattern_AlwaysPassesIt`: 1000 generated SQL Server passwords pass the pattern.

## Docs

`docs/user-guide/docker-apps.md` (the template list, Dragonfly's memory per thread), `docs/roadmap.md`.
