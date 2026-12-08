# Overview by runtime (design, 2026-12-08)

## Problem

The Overview page read five lists from the browser (servers twice, clusters, runs twice) and knew nothing about the
workspace's runtime mode: a Docker-only workspace saw Clusters and Nodes, and its Docker apps and their runs never
appeared ("Recent runs" held provisioning runs only).

## Decision

- **One call**: `GET /api/v1/workspaces/{ws}/overview` (`IOverviewService`), built from the existing named queries
  (a list with `take: 0` answers a count); no table of its own.
- **The runtime mode decides** (section `navigation`, default `docker`): `docker` returns `docker`, `kubernetes`
  returns `kubernetes`, `all` both; the hidden one is `null` and **not read**.
- **Runs** merge the kinds shown: provisioning always, Docker app runs with Docker, application runs with Kubernetes;
  `running` and `total` add those kinds; `recent` = the 5 newest across them, each with its `kind` (which run page
  opens it).
- Hosts and clusters: the first 8 by name; the counts always cover all.

## UI

| Mode | Stat tiles | Lists |
|---|---|---|
| `docker` | Servers · Docker hosts · Docker apps (deployed / total) · Runs in progress | Docker hosts · Recent runs |
| `kubernetes` | Servers · Clusters · Nodes · Runs in progress | Clusters · Recent runs |
| `all` | Servers · Docker hosts · Clusters · Runs in progress | Docker hosts · Clusters · Recent runs |

Api: `docs/api/overview.md`.
