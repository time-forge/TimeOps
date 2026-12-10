# Monitoring

**Observe → Monitoring** shows your servers, clusters and applications **right now**, and what needs attention. It
refreshes every 30 seconds while **Live** is on (green). Click it to pause (**Paused**: the page keeps what it shows,
handy while reading a long list); the circular arrow reloads now, paused or not.

## Needs attention

The top card lists problems, the most serious first, each linked to the page to open:

| Red (critical) | Amber (warning) |
|---|---|
| A server is unreachable | A server reports a warning |
| A cluster cannot be read | A server's disk or memory is at 90 % or more |
| A node is not ready | A pod keeps restarting (5 times or more) |
| A pod is failing (CrashLoopBackOff, ImagePullBackOff, Error…) | |
| An application is degraded (one of its pods fails) | |

"Nothing needs attention" means none of these was found.

## Servers

One card per server: status, CPU, memory and disk now, and a CPU line over the last hour (the samples TimeOps takes
over SSH; the period is your administrator's `Monitoring:RetentionMinutes`).

## Clusters

One card per cluster: ready nodes, CPU and memory used against capacity, and pods (starting, failing). The usage comes
from **metrics-server**, which k3s installs by default; without it the card says so and shows counts only. A cluster
that does not answer within 10 seconds is shown as **unreachable** with the reason, and the rest of the page still
loads.

## Applications

Every application, problems first:

| Health | Meaning |
|---|---|
| Healthy | All its pods run and are ready (or finished) |
| Progressing | Pods are starting or not ready yet |
| Degraded | A pod is failing: open the application to see which and read its logs |
| Not deployed | Never applied |
| No pods | Applied, but it runs no pods (only ConfigMaps, CRDs…) |
| Unknown | Its cluster could not be read |

Pods, restarts, CPU and memory are the sums of the application's pods.

## Limits of this first version

There is no long history yet (only the servers' last hour) and no alerts. Both are planned: alerts on these numbers,
then longer history from Prometheus.

## Metrics and logs of your own apps: Prometheus, Grafana, Loki, Alloy

The Monitoring page shows what TimeOps reads itself. For dashboards, history and logs of everything on a Docker host,
install five templates (**New app → From a template**), all on the same Docker host so they find each other by **app
name** over the host's shared network. None needs a database, and none publishes a port by default:

| Template | What it does | How many |
|---|---|---|
| **Node exporter** | The server's CPU, memory, disk and load on `/metrics` | one per Docker host |
| **Alloy (logs)** | Sends the logs of every container on the host to Loki, labelled `container`, `compose_project`, `compose_service` and `host` | one per Docker host |
| **Prometheus** | Calls `/metrics` of its targets every interval and keeps the numbers (**Retention**, default 15 days) | one |
| **Loki** | Keeps the logs Alloy sends (**Retention**, default 15 days) | one |
| **Grafana** | Dashboards and alerts over Prometheus and Loki | one |

In this order, with the default names:

1. **Node exporter**, named `node-exporter`.
2. **Loki**, named `loki`.
3. **Alloy (logs)**: **Loki URL** `http://loki:3100`; **Host label** = the server's name (it tells servers apart in Loki).
4. **Prometheus**: **Scrape targets** `node-exporter:9100` (add other apps that expose `/metrics`, comma-separated, e.g.
   `node-exporter:9100,my-api:8080`).
5. **Grafana**: **Prometheus URL** `http://prometheus:9090`, **Loki URL** `http://loki:3100`. Add a domain on its Domains
   tab, put `https://<domain>` in **Public URL**, apply, and sign in as the administrator (reveal the generated password
   on the app page).

In Grafana, **Explore → Loki** shows the logs: e.g. `{compose_project="shop-abc123"}` for one app (its compose project is
on the app page) or `{container="shop-abc123-web-1"}`. **Explore → Prometheus** has the numbers; import a "Node exporter
full" dashboard for the server.

Things to know:

- **Prometheus, Loki, Alloy and node-exporter have no login.** Keep their host port empty and give them no domain: only
  Grafana is meant to be opened.
- Node exporter reads the host's `/proc`, `/sys` and file systems read-only and sees its processes; its network numbers
  are the container's, not the server's interfaces.
- Alloy reads Docker's log files read-only from `/var/lib/docker/containers` (no Docker socket). Only containers logging
  with the default `json-file` driver are sent; a Docker with another data root (rootless, moved) needs the mount edited.
- Apps on **another** Docker host are not on this host's shared network: publish the port there (behind a firewall) and
  use `<server>:<port>` as the target or URL.
