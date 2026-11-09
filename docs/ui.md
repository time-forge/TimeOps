# TimeOps UI

Information architecture, routes and phasing for the React app in `frontend/`. Visual reference: the KubeLens
mockup (Lens-style Kubernetes dashboard). **The UI must match it element for element** (layout, sparklines,
badges, toggles, counts, typography); only the code is rewritten for our stack (routing, shadcn/Base UI, theme
tokens instead of hard-coded colors, real data hooks). Any visual deviation is listed here with its reason.
Conventions: `.claude/rules/frontend.md`.

Port status: Cluster Overview and metric cards are ported faithfully. Still simplified and to be re-ported from the
reference: header (Clusters count, Create, Live/refresh), sidebar (collapsible sections, colored count badges),
cluster fleet, Nodes, Pods, Events, bottom dock (Terminal/Logs/Port forwards tabs).

## Principles

- **Two levels.** *Global* holds what is not tied to one cluster (servers, the cluster fleet, apps, builds,
  domains, integrations, runs). *Cluster* holds that cluster's Kubernetes resources, Lens-style.
- **TimeOps concepts are global, raw Kubernetes resources live in a cluster.** An app can deploy to several
  clusters. Workloads deployed by TimeOps carry the label `timeops.io/app` and link back to their app.
- **Dark theme by default** (shadcn tokens in `src/index.css`); light theme later without touching components.
- **Unbuilt features are hidden**, not shown as "coming soon". The navigation config marks what each phase enables.

## Layout

```
┌──────────────────────────────────────────────────────────────────────────────────────────┐
│ [TimeOps] [● Home ▾ / ● home-k3s ▾] [ns ▾ (cluster only)]   [⌘K Search]   [+ Create ▾] [● Live] │
├──────────────┬───────────────────────────────────────────────────────────────────────────┤
│ sidebar      │ page                                                                      │
│ (global or   │                                                                           │
│  cluster)    ├───────────────────────────────────────────────────────────────────────────┤
│              │ bottom dock: Logs · Terminal · Port forwards (collapsible)                │
└──────────────┴───────────────────────────────────────────────────────────────────────────┘
```

- **Context switcher** (header): "Home" or one cluster. Choosing a cluster opens `/clusters/$clusterId`.
- **Namespace filter**: only inside a cluster; stored in the `ns` search param so links keep it.
- **⌘K command menu**: jump to any page, cluster or (later) resource.
- **Create ▾** depends on context: global → Server, Cluster, App; cluster → Resource from YAML.
- **Bottom dock** is shared: run logs (provisioning, builds) at the global level, pod logs/shell in a cluster.

## Navigation

```
Global (Home)                              Cluster
─────────────                              ───────
Overview                                   ← All clusters
INFRASTRUCTURE                             CLUSTER
  Servers                                    Overview · Nodes · Namespaces · Events
  Clusters            fleet view           WORKLOADS
DELIVERY                                     Deployments · Pods · StatefulSets · DaemonSets · Jobs
  Apps · Builds · Deployments              NETWORK
NETWORKING                                   Services · Ingresses
  Domains · Certificates                   CONFIG & STORAGE
INTEGRATIONS                                 ConfigMaps · Secrets · PVCs
  Git · Registries · DNS providers         TOOLS & DIAGNOSTICS
ACTIVITY                                     Port forwards · Shell · Logs
  Runs                                     PROVISIONING      (clusters TimeOps created)
───────                                      Nodes & versions · Apply · Runs
Settings
```

## Routes (TanStack Router, file-based)

| Route | Page |
|---|---|
| `/` | Global overview |
| `/servers` | Servers |
| `/clusters` | Cluster fleet |
| `/clusters/$clusterId` | Cluster overview |
| `/clusters/$clusterId/nodes` · `/events` · `/pods` · … | Cluster resources (`?ns=` filter) |
| `/clusters/$clusterId/$resource` | Placeholder for resource pages not built yet |
| `/runs` | All runs (provision, build, deploy) |
| `/settings` | Settings |

## Data: mocks first, real Api later

- Pages call hooks in `src/hooks/api/` → services in `src/services/api/`. Pages never import mocks.
- Each service has a mock implementation in `src/mocks/` selected by `VITE_USE_MOCKS=true` (`.env.development`).
  Production builds never use mocks.
- Mock types live in `src/@types/models/` until the Api exists; then they are replaced by types generated from
  OpenAPI (`src/@types/api.gen.ts`) and each service switches to its HTTP implementation, one service at a time.
- Realtime (run logs, events) is simulated in mocks; later it comes from SignalR (`src/lib/signalr.ts`).

## Phases

| Phase | Global | Cluster |
|---|---|---|
| **1 (now, mock data)** — built | Overview, Servers, Clusters, Runs, Settings; header, ⌘K menu, dock shell | Overview, Nodes, Pods, Events; other resources as placeholders |
| 1 (next, mock data) | Create ▾ (Add server, Create/Import cluster forms), run log in the dock | Provisioning page |
| 1 (real Api) | same, wired to the Api | Overview, Nodes, Events from the Kubernetes API; Provisioning |
| Later | Apps, Builds, Deployments, Domains, Certificates, Integrations | Workloads, Network, Config & Storage, YAML edit, Scale, Logs, Shell, Port forwards |

Shell and port forwarding need the Api to proxy Kubernetes exec/port-forward: safe in desktop (local) mode; server
mode needs authorization first.
