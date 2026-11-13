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
