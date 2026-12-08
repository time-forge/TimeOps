# Docker database templates: MariaDB, Dragonfly, ClickHouse

Status: built (2026-12-08). Builds on `2026-12-04-docker-templates-design.md` and `2026-12-08-docker-resource-limits-design.md`.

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

## Tests

- `BuiltInTemplates_RenderWithDefaults_AndDescribeAConnection`: the three new names (service, port, category, icon).
- `Template_StartsHealthy_AndLogsIn_OnRealDocker` (opt-in, `TIMEOPS_DOCKER_E2E=1`): the three new templates.

## Docs

`docs/user-guide/docker-apps.md` (the template list, Dragonfly's memory per thread), `docs/roadmap.md`.
