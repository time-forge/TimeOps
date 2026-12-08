# TimeOps UI

Information architecture, routes and phasing for the React app in `frontend/`. **This document is the UI spec**
(layout, pages, components, tokens). The first pages were ported from an early mockup (a desktop-IDE-style Kubernetes
dashboard, "the reference" below); it no longer binds the UI, and the deviations listed below only explain why a
page differs from that first port. Conventions: `.claude/rules/frontend.md`.

Cluster pages: the Cluster Overview has metric cards; cluster resource pages (2026-11-11) show a title
with count, status quick filters (pods), search bar with "Showing N of M", icon tile per row, status pills, ready
counts, restart badges, CPU / memory cells, Scale / Restart / YAML / delete actions, YAML editor dialog. Details under
"Cluster resource pages" below. The reference's bottom dock (Terminal/Logs/Port forwards tabs) was removed: see "No
bottom dock" below.

## Principles

- **Two levels.** _Global_ holds what is not tied to one cluster (servers, the cluster fleet, apps, builds,
  domains, integrations, runs). _Cluster_ holds that cluster's Kubernetes resources, desktop-IDE style.
- **TimeOps concepts are global, raw Kubernetes resources live in a cluster.** An app can deploy to several
  clusters. Workloads deployed by TimeOps carry the label `timeops.io/app` and link back to their app.
- **Theme** (controls and radius shadcn): tokens in `src/index.css`, components use tokens only.
  - Colours: indigo accent `#635bff` (dark: text `#8e84ff`); buttons `#5544f6` light (one step darker, white text 5.9:1),
    `#6454fd` dark (`--primary`, `--primary-hover`, `--primary-soft` for tinted tiles,
    `--primary-text` for accent text), status emerald / amber / rose with `-soft` fills, info blue (`--success-soft`, ...),
    slate text (`--foreground`, `--subtle-foreground`, `--muted-foreground`); charts indigo, rose, blue,
    amber, slate (`--palette-*` carries the same five).
  - Surfaces: `--page` (behind the shell), `--background` (shell, sidebar, header), `--main` (centre column),
    `--surface` / `--surface-hover` (cards, toolbars, lists), `--raised` (a row or panel on a surface), `--field`
    (inputs, segmented controls). `tint` / `tint-strong` mix a `--tint-color`
    into the shell colour.
  - Light: white shell on lavender `#f3f2fa`; dark (default): deep navy `#13161f` on `#0b0d14`. No ambient glow, no
    glass: surfaces are opaque.
  - Fonts: Plus Jakarta Sans (text), JetBrains Mono (mono), bundled with `@fontsource` (no CDN: the desktop app works
    offline).
  - Switching: header Sun/Moon menu (Light · Dark · System) and "Toggle theme" in ⌘K. The choice is stored in
    `localStorage` (`timeops.theme`, default dark); an inline script in `index.html` sets the `dark` class before the
    first paint (no flash). Toasts, the YAML editor and the run log follow the theme (the log has its own ANSI palette
    per theme, `run-log.tsx`).
- **Controls are shadcn components** (Button, Input / InputGroup, Select, Tabs, DropdownMenu, Badge, Skeleton) with
  their own size and radius, on every page: no hand-written pills, segmented
  switches or chips. Variants carry the meaning (`default` = the main action, `outline` = the others, `destructive` =
  delete / uninstall); a state colour is added with token classes (e.g. Plan in `warning` while changes are pending).
- **Control height** comes from one token (`--control-height` = 32px in `src/index.css`, utilities `h-control` /
  `size-control`): Button default / sm / icon / icon-sm, Input, InputGroup, Select (both sizes), Combobox, TabsList.
  Only xs (24px, buttons inside a cell or an input) and lg (36px) differ. Never set `h-7` / `h-8` on a control.
- **Button metrics** (2026-12-05; `components/ui/button.tsx`): default and sm are the same, 12px text
  (`text-xs`), 14px side padding (12px on the icon side), 14px icons, 6px gap. Change them there only, never per page.
- **Fields** keep 14px text and 12px side padding.
  Fields, buttons and tabs show focus and errors with their border colour only (no 3px ring); checkboxes and sidebar
  items keep their keyboard-only focus ring.
- **Text colours: three tiers**: `foreground` for names, titles and values; `subtle-foreground` for
  secondary data in a row or line (namespace, host, version, description, URL, triggered by); `muted-foreground`
  for labels (`dt`, column headers), times and ages, counts like "3 selected", hints, page descriptions and empty
  states. Pick by role, never by look.
- **Page header**: `PageHeader` everywhere a page has a title block: title (+ kind icon), a count badge (`PageCount`,
  mono, muted), one description line, actions on the right. List pages draw no line under it (the table's top
  border is the one line); other pages keep the divider.
- **Page tabs**: `PageTabs` (`components/shared/page-tabs.tsx`) for a page split into tabs (an application, Domains,
  Settings): line tabs on the left, one full-width line under them, the active tab underlined in **primary** (text
  stays `foreground`, like the active sidebar item uses primary). The tab lives in the URL (`?tab=`). The boxed
  `Tabs` (default variant) stays for small switches inside a card or dialog.
- **Type sizes**: page titles `text-page-title` (token in `src/index.css`: 24px bold, tight), nothing below
  12px (`text-xs`) except mono sublines in tables (11.5px) and the glyphs inside the application graph
  (`kind-icon.tsx`, `resource-node-card.tsx`: fixed-size canvas nodes).
- **Tables and sidebar**: header 12px medium muted, normal case, no fill; body 13px; rows hover `raised`;
  healthy row icon tiles `primary-soft`, a state colour only when a row needs attention. The active sidebar item is
  solid `primary` with white text (`primary-hover` on hover), its count in white.
- **Radius is one value, 6px** (`--radius` in `src/index.css`, 2026-12-05) for every component: buttons, inputs,
  selects, tabs, cards, panels, dialogs, menus, popovers, sidebar items, menu items, alerts, rows, code frames,
  skeletons. `rounded-md`, `rounded-lg`, `rounded-xl` and `rounded-control` all resolve to it (kept so shadcn
  components need no edits); hand-drawn shapes use `rounded-lg`. Exceptions: `rounded-sm` (4px) only for small parts
  nested inside a control (tab triggers, input-group buttons, kbd, combobox chips); `rounded-full` for pills
  (`Badge` / `ToneBadge`), status dots, avatars and icon discs. Not used outside `components/ui/`: `rounded` (4px),
  `rounded-sm`, `rounded-2xl` and larger, `rounded-[…]`.

- **Planned features are shown as "Soon"** in the global navigation (dimmed, no link; see "Navigation"), so the menu
  shows the whole product. Inside a page, unbuilt actions stay hidden.

## Layout

```
┌──────────────────────────────────────────────────────────────────────────────────────────┐
│ [TimeOps] [● Home ▾ / ● home-k3s ▾] [ns ▾ (cluster only)]   [⌘K Search]   [+ Create ▾] [● Live] │
├──────────────┬───────────────────────────────────────────────────────────────────────────┤
│ sidebar      │ page                                                                      │
│ (global or   │                                                                           │
│  cluster)    │                                                                           │
└──────────────┴───────────────────────────────────────────────────────────────────────────┘
```

- **Context switcher** (header): "Home" or one cluster. Choosing a cluster opens `/clusters/$clusterId`.
- **Namespace filter**: only inside a cluster; stored in the `ns` search param so links keep it.
- **⌘K command menu**: jump to any page, cluster or (later) resource.
- **Create ▾** depends on context: global → Server, Cluster, App; cluster → Resource from YAML.
- **No bottom dock**: the reference's dock took space on every page and stayed empty (the run page and the server
  terminal page already show logs and shells full size). Later, if needed: a header "N running" indicator fed by a
  workspace-level SignalR event (no polling), opening a Sheet with a run's live log; pod logs get a Sheet. The pod
  shell is a fixed panel at the bottom for now (below), to be reworked later.

## Navigation

```
Global (workspace)                         Cluster
──────────────────                         ───────
Overview                                   ← All clusters
INFRASTRUCTURE                             CLUSTER
  Servers                                    Overview · Nodes · Namespaces · Events
DOCKER                 (runtime: docker)   WORKLOADS
  Hosts · Apps                               Deployments · Pods · StatefulSets · DaemonSets · Jobs
KUBERNETES         (runtime: kubernetes)   NETWORK
  Clusters · Apps · Environments             Services · Ingresses
  Charts · Catalog (soon)                  CONFIG & STORAGE
SOURCE & BUILD                               ConfigMaps · Secrets · PVCs
  Repositories                             TOOLS & DIAGNOSTICS
  Builds (soon) · Registries (soon)          Port forwards
NETWORKING                                 PROVISIONING      (clusters TimeOps created)
  Domains · Certificates (soon)              Nodes & versions · Apply
OBSERVE
  Runs · Monitoring
  Audit log · Alerts (soon)
SECURITY
  Secrets · Credentials
───────
Settings          (Users & roles, Integrations: hidden until built)
```

- **Sections by runtime** (spec `2026-12-08-settings-table-design.md`): the Docker and Kubernetes sections carry a
  `runtime`; the workspace's **runtime mode** (Settings → Navigation: Docker (default) · Kubernetes · All, stored per workspace,
  admins change it) hides the other runtime's section in the sidebar and the ⌘K menu (the ⌘K cluster list too).
  Shared sections are always shown. It never hides data: routes and links keep working. Until the mode is loaded the
  menus show the default (`docker`). Inside a section an item is just "Apps"; ⌘K names it "Docker apps" / "Kubernetes apps"
  (`commandTitle`).
- **Planned modules are shown, marked "Soon"** (`soon: "<one line>"` in `config/navigation.ts`): dimmed, a "Soon"
  badge, the line as tooltip, no link, left out of the ⌘K menu. They show where TimeOps is going; when a page ships,
  its entry gets a route instead. Roadmap: `docs/roadmap.md`.
- The workspace is the project: there is no project level above environments. Environments are named freely per
  workspace (`dev`, `prod`, `N8n dev env`) and each application picks one.

## Routes (TanStack Router, file-based)

| Route                                                                          | Page                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                          |
| ------------------------------------------------------------------------------ | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `/`                                                                            | Global overview                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                               |
| `/servers`                                                                     | Servers                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                       |
| `/servers/$serverId`                                                           | Server detail                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                 |
| `/servers/$serverId/terminal`                                                  | Interactive SSH terminal of one server (file `$serverId_.terminal.tsx`)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                       |
| `/clusters`                                                                    | Clusters (real): list, "Add cluster" ▾ (From server / Import kubeconfig), test, replace kubeconfig, delete                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                    |
| `/clusters/$clusterId`                                                         | Cluster overview: status, version, nodes (TimeOps servers, or the API's node count for imported clusters), its applications; "Replace kubeconfig" for imported clusters, "Refresh credentials" for server clusters                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                            |
| `/clusters/$clusterId/nodes` · `/namespaces` · `/events`                       | Read-only lists (nodes with capacity, usage and pod count; namespaces; events newest first)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                   |
| `/clusters/$clusterId/deployments` · `/statefulsets` · `/daemonsets` · `/jobs` | Workloads: YAML view / edit, delete; Scale (deployments, statefulsets) and Restart (+ daemonsets)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                             |
| `/clusters/$clusterId/pods`                                                    | Pods: status tabs (All / Running / CrashLoopBackOff / Pending); columns Containers (one **circle** per container: green running + ready, amber not ready / waiting, red failing, grey terminated with exit 0; hover for state and reason), Controlled by (linked when TimeOps has the owner's page), QoS; logs Sheet, YAML, delete                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                       |
| `/clusters/$clusterId/services` · `/ingresses` · `/configmaps` · `/pvcs`       | Network, config and storage: YAML view / edit, delete; ConfigMaps also a row **Detail** sheet (Properties, Events, Data with values shown as text, edit / add / remove keys, binary keys by size, Save; Edit YAML; Delete)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                         |
| `/clusters/$clusterId/secrets`                                                 | Secrets: key names and sizes in the list; row **Detail** opens the detail sheet (Properties, Events, Data with masked values, eye per key, edit / add / remove keys, Save; Edit YAML with base64 `data`; Delete)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                          |
| `/clusters/$clusterId/$resource`                                               | Pages in the navigation not built yet (port forwards, provisioning): "Coming later"                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                           |
| `/applications`                                                                | Applications (standard list: search, cluster filter, sort, paging; **Health** column from `GET …/app-health` for the page's rows: state badge (healthy success, progressing info, degraded danger, missing / unknown warning, not deployed / suspended muted), tooltip with reason, message and failing objects, the check's age; "not checked yet" before the first check)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                            |
| `/docker-hosts` | Docker hosts: list (server, Docker / Compose versions, sudo, last check or its error, application count, Proxy column: state badge, domain count, Install / Settings opening the proxy dialog: public IPv4 / IPv6 with Detect from the host and Save addresses; Let's Encrypt email and staging checkbox before install; Install proxy opens the proxy app's run; a Base domains row (the host's base domains, default marked, Manage → `/domains?tab=base`); once installed, a Certificate authority row: Let's Encrypt production / staging and Switch to … (confirm: certificates moved aside, the proxy restarts) opening the proxy app's run), "Add Docker host" dialog (server, name), Check, delete with type-to-confirm |
| `/docker-apps` | Docker apps (the standard list: search, Docker host filter, count, sort, paging; application + template subline, host, state (Error when the last run failed or was interrupted, else Running / Degraded / Stopped / Not deployed from deployed + running / total containers; a "changes not applied" badge when `needsApply`; "checked … ago" and, when the host could not be read, the `unknown` health badge instead, from `GET …/app-health?kind=docker_application`), "x/y up", last run (mode, status when not succeeded, age), created) |
| `/docker-apps/new` | New Docker app: **Configuration source** cards (From a template, the default · Compose file); Compose: host, name (compose project), start timeout, secret group, compose file (YAML editor); Template: host, name, template select (title · category, version; description below), the form rendered from the template's inputs, secret group; Create or Create & plan (`?dockerHostId=` preselects the host) |
| `/domains?tab=&q=&cert=&sortBy=&sortDesc=&page=&pageSize=` | Domains (Networking), line tabs **Domains** and **Base domains** (`?tab=base`). **Domains**: every domain of the workspace, read-only (`GET /domains`). Search, certificate filter (all, expiring within 14 days, renewal overdue, pending, issued, staging, failed, not checked, HTTP only), table: domain (link, path, generated), application (link to its Domains tab) + Docker host, route badge, DNS badge, Certificate (`CertificateStatus`), Expires (sortable). Polls every 30 s while a certificate is pending. Empty state links to Docker apps. **Base domains** (`BaseDomainsTab`, `components/domains/base-domains.tsx`): count, Add base domain (dialog: name without `*.`, Docker host, "Default of this Docker host"); table: `*.name` + default badge, Docker host, wildcard DNS badge (+ answered addresses, checked ago), records to create; per row Make default (non-default only), Check DNS, Delete (type-to-confirm the name) |
| `/docker-apps/$appId?tab=&run=&container=` | Docker app: header card (back, name, state, "changes not applied", host · template · containers · last apply · last run; Apply (confirm), Plan, Uninstall (confirm), Delete / Forget (type-to-confirm)); run-start and refresh errors as inline banners (`DOCKER_APP_HOST_BUSY`: **Inspect active run** opens the run keeping the host busy in a sheet, found with `?dockerHostId=`); line tabs **Containers** (Refresh, connection card for template apps, table: service + container name, image, state, ports, status, a Logs button opening the Logs tab on that container), **Domains** (`DockerDomainsTab`; on the host's proxy app (`proxy.appId` = this app) only a note that the proxy has no domains of its own, with a link to Networking → Domains; otherwise: count / max and the host's public address; Recheck, DNS records (dialog: missing A / AAAA records + BIND snippet with copy), Sync routes, Generate domain (`<app>.<default base domain>`) or Generate test domain (sslip.io, without a default base domain), Add domain; a warning banner when the host has no running proxy; table: domain (link, path, generated badge, warnings), target `service:port` or `→ redirect`, route badge (syncing / active / failed + error / waiting for proxy / inactive), DNS badge (+ answered addresses), Certificate (`CertificateStatus`, `components/domains/`: badge pending / issued / staging / failed / not checked, amber when it ends within 14 days or its renewal is overdue, "expires in N days" (+ "· renewal overdue"); the popover adds a Renewal row (by / overdue since); click opens issuer, expiry, last check, the CA's error and the hint); Recheck (DNS and certificates); per row Check DNS and certificate, Edit, Delete. Add / edit dialog: domain (with base domains on the host: a name plus a suffix select `.<base domain>` / Custom domain, the default first; editing a name directly under a base domain opens split), action (serve, or redirect to a domain that is not a redirect), service + container port, path, strip path, HTTPS, HSTS (only with HTTPS, with a one-line warning; an HSTS badge next to the domain); polls every 2 s while a domain is syncing), **Exec** (`?container=` shared with Logs: the same Select, Connect / Disconnect (the shell opens only on Connect: switching tabs opens nothing and records nothing), then `DockerContainerShell` over `OpenDockerContainer`, always dark like the other terminals; a row's Exec button opens it, disabled for a stopped container. Mockup difference: a real terminal (vim, top, Ctrl+C) instead of the mockup's one-line command runner with a shell select and quick-inspect buttons), **Logs** (`?container=`: a Select of the app's containers (service, name, state) + the container's state, then `DockerContainerLogs`: the host-level container log in the same `LogViewer` as pod logs (`components/logs/log-viewer.tsx`, `lib/logs.ts`: the one log body for pod and container logs); Live every 10 seconds, off for a stopped container), **Configuration** (inline form: start timeout, secret group, template inputs with audited reveal + generated compose read-only, or the compose editor with Insert secret; Save configuration), **Runs** (history list + the selected run inline: steps, compose snapshot, changes, live log, cancel, Open → run page). A started run opens the Runs tab on it. Mockup differences: no status filter (the state is derived, the Api cannot filter by it), no CPU / memory / container id or description (the Api has no such data), no "Replace with closest secret" (the suggestion is in the message only); the source cards and run history rows are `Button`s with `h-auto!` (multi-line content), state colours as token classes |
| `/docker-app-runs/$runId` | Docker app run: steps, changes (plan / apply: action badge per container, a warning when services get recreated), containers, live log (`SubscribeDocker`), View compose, Apply this plan (succeeded plans), Cancel |
| `/applications/new`                                                            | New application (`?clusterId=` preselects the cluster)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                        |
| `/applications/$appId`                                                         | Application (see "Application page"): breadcrumb with a resource filter and the Topology / Tree switch, action buttons, status columns, live graph or tree; **Details** sheet = source form (**Secret group**: one picker, full width, on top of `default` (sends `[default, picked]`); applications saved with another layout keep the ordered list with position, move up / down, detach, "Attach a group…", "wins on conflicts" on the last; values / YAML in CodeMirror with "Insert secret" listing only the secrets the attached groups resolve, **Advanced** collapsible (shadcn, closed by default, kept open while a field inside has an error; the closed header summarises its values): managed Secret section, adopt existing, overwrite secrets, health timeout), Plan / Apply / Uninstall / Forget, History and rollback |
| `/application-runs/$runId`                                                     | Application run: steps, objects table (create / update / unchanged / conflict / prune / kept / delete), secret versions used (with their group), leak warnings, live log                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                      |
| `/credentials`                                                                 | Credential library: list (name + description or key fingerprint, _managed_ badge for the TimeOps key, kind + username, used by, updated), New credential (name, kind select, the kind's fields; secrets write-only, empty keeps on edit), edit, delete with type-to-confirm (disabled while used; none for the TimeOps key). Not paged. The same dialog opens from the `CredentialSelect` picker ("New") in the server dialog's **Saved** tab and the repository dialog                                                                                                                                                                                                                                                                                                                                                                                                       |
| `/environments`                                                                | Environments in promotion order: colour badge (lock when protected), description, rules summary, application count and "N outside its rules" warning, move up / down, New / Edit dialog (name, colour (`ColorPicker`: Presets tab with theme tones and fixed colours, Custom tab with a colour area, hue slider and `#rrggbb` field), description, protected, rule rows: cluster or "Any cluster", namespace pattern, Default / Only), delete with type-to-confirm. Applications show the badge in a column and filter by it; the application form's Environment select is pre-filled by the rules; protected apply / uninstall / rollback / apply again type the environment's name                                                                                                                                                                                          |
| `/charts`                                                                      | Charts (docs/api/charts.md): repository picker (Combobox: repositories the workspace's applications use with their count, built-in suggestions, or any typed URL; Enter / **Load**), search box, refresh (revalidates the index), "Read … ago"; table: icon (https only, no referrer, package icon fallback), name, deprecated badge, description, latest stable version, app version, version count; a row opens the **chart sheet**: icon, name, repository, version Select (pre-release / deprecated badges), **Create application** (→ `/applications/new` with repository, chart and version), metadata (app version, Kubernetes, published, home, sources, maintainers, keywords), Tabs README (`Markdown`: GFM, no raw HTML, http(s) links / images only) and Default values (read-only YAML editor). `repo`, `q`, `chart`, `version` are in the URL |
| `/monitoring`                                                                  | Monitoring (step 1; **Live** toggle as on the cluster pages: refetch every 30 s, "Paused" when off; refresh icon button): "Needs attention" card (critical / warning, each linked); one column, each section shown only when the workspace has such items: server cards (status, CPU / memory / disk bars, CPU sparkline), cluster cards (ready nodes, CPU / memory against capacity, pods starting / failing, or the unreachable reason), applications table problems first (health badge, pods ready, restarts, CPU, memory, environment badge)                                                                                                                                                                                                                                                                                                                             |
| `/audit`                                                                       | Audit log: time range (24 h / 7 / 30 / 90 days), category, cluster and search filters in the URL; When, Actor, Action (+ "secret" badge for reveals and credential uses), Object, Details summary; row → sheet with outcome, object key, details JSON, trace id. Cursor paging with **Load more** instead of the page footer (the trail has no total)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                         |
| `/secrets`                                                                     | Workspace secrets: list (name, **group**, description, version, updated, used by, "N need apply"), a group filter ("All groups" + each), **Groups** (Sheet: each group with default badge, secret count, "Usable in" scopes, attached applications; New group / Edit = name (fixed after creation), description, scopes as cluster ("Any cluster" or one) + namespace pattern rows; delete disabled with the reason while default, non-empty or attached), New secret (group select preset to the filter, else `default`; name preview "will be saved as `DB_PASSWORD`", masked value), Edit (new value + description; the applications using it with checkboxes, default **Save and apply**, "Only save", then each application's run or skip reason; database-password note), delete with type-to-confirm (disabled while in use). Not paged: the whole list                |
| `/runs`                                                                        | All runs (provision, build, deploy)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                           |
| `/settings`                                                                    | Settings, full width, one tab per area (`?tab=`, line tabs like an application's page): **General** (Navigation card: runtime mode Docker (default) · Kubernetes · All; admins change it, others read-only); **Access tokens** (list, create with workspaces / scopes / expiry, value shown once with Claude Code and connector snippets, revoke; system admins: *All users* tab); **Instance domain**, system admins only (proxy select, domain fields shared with Add domain, HTTPS / HSTS, status, Remove) |

## Data

Every page uses the real Api (2026-11-10: the cluster and kube mocks were removed with the Kubernetes deploy feature;
2026-12-07: the unused mock mechanism, the header's Live badge and the Settings "Data source" card were removed).

### History: mocks first, real Api later

- Pages call hooks in `src/hooks/api/` → services in `src/services/api/`. Pages never import mocks.
- Each service had a mock implementation in `src/mocks/`, selected by `VITE_USE_MOCKS=true` (removed 2026-12-07).
- Mock types live in `src/@types/models/` until the Api exists; then they are replaced by types generated from
  OpenAPI (`src/@types/api.gen.ts`) and each service switches to its HTTP implementation, one service at a time.
- Realtime (run logs, events) is simulated in mocks; later it comes from SignalR (`src/lib/signalr.ts`).

## Phases

| Phase                           | Global                                                                                                | Cluster                                                                                                                |
| ------------------------------- | ----------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------- |
| **1 (now, mock data)** — built  | Overview, Servers, Clusters, Runs, Settings; header, ⌘K menu                                          | Overview, Nodes, Pods, Events; other resources as placeholders                                                         |
| 1 (next, mock data)             | Create ▾ (Add server, Create/Import cluster forms), header "N running" indicator over SignalR (later) | Provisioning page                                                                                                      |
| 1 (real Api) — built 2026-11-10 | Clusters (from a k3s server), Applications, application runs                                          | Overview (status, nodes, applications); resource pages "coming with cluster resources"                                 |
| 1 (real Api) — built 2026-11-11 |                                                                                                       | Nodes, Namespaces, Events, Workloads, Network, Config & Storage; YAML edit, delete, Scale, Restart, pod logs (polling) |
| 1 (next)                        |                                                                                                       | Provisioning                                                                                                           |
| Later                           | Apps, Builds, Deployments, Domains, Certificates, Integrations                                        | Watch (realtime), Port forwards, CRDs, permissions                                                                     |

Port forwarding needs the Api to proxy Kubernetes port-forward: safe in desktop (local) mode; server mode needs
authorization first. The pod shell (exec) is built (2026-11-11) and open to every signed-in user, like the server
terminal; permissions come later.

## Cluster resource pages

`components/cluster-resources/ResourceListPage` renders every kind; API: `docs/api/cluster-resources.md`.

- **Data:** the Api returns the whole list of a kind (capped at 2000, a banner when truncated); search, sort and
  paging happen in the browser (exception to the server-side list rule, `.claude/rules/frontend.md`). Search, sort and
  page are page state (not in the URL); the namespace filter is `?ns=` (shared by every cluster page).
- **Refresh:** polling every 5 s while the tab is visible; the page's **Live** button pauses it (store `livePolling`,
  shared by the pages), the refresh button reloads now. Watch over SignalR comes later.
- **Managed objects** (`meta.appId`): an `app` badge links to the application; edit, scale, restart and delete show
  a warning that the application's next deploy restores its fields (or recreates a deleted object).
- **YAML editor** (port of `YamlEditorModal`): CodeMirror; the button reads **Save** (a replace, conditional on the
  version opened) instead of the reference's "Apply Manifest (kubectl apply)"; a conflict offers "Reload".
- **Secret detail sheet** (`components/cluster-resources/secret-detail-sheet.tsx`): header icons Edit
  (YAML), Delete, close; Properties (created, name, namespace link, labels, annotations, type, application); Events;
  Data. **Values are masked** (`••••`) instead of shown in base64; the first eye click loads every
  value in one audited call (`secret.reveal`) and the eye then only shows / hides. Values are edited as plain text and
  saved with a conflict check; keys filled from a workspace secret show "the next apply writes it again" with a link.
  Values leave the browser cache when the sheet closes.
- **ConfigMap detail sheet** (`components/cluster-resources/configmap-detail-sheet.tsx`): same layout and header as the
  Secret sheet (shared parts in `resource-detail-parts.tsx`); values are plain text, shown without a mask or reveal
  (they are not secret), edited in place and saved with a conflict check; binary keys show their size and can only be
  removed; a managed ConfigMap shows the managed warning above the data.
- **Selection and bulk delete** (kinds that can be deleted): a checkbox column for the rows of the current page.
  Selecting replaces "Showing N of M" with "N selected", **Clear** and **Delete (N)**. One selected row uses the
  single delete dialog (type its name); several ask to type `delete N <kind>` (e.g. `delete 3 pods`), list five names
  and "and N more", and warn when some are managed by an application. Deletes run 5 at a time, each tied to the
  object's uid (a pod recreated meanwhile is left alone); one toast reports deleted / already gone / recreated / failed.
- **Pod shell** (`components/cluster-resources/pod-shell-panel.tsx`): the **Shell** row button on Pods (disabled when the
  pod is not Running) opens a panel fixed to the bottom of the window (45% height, always dark like the server
  terminal): pod name, status, a container picker ("default container" + the pod's containers; changing it opens a new
  session), Reconnect when closed, and **×** to end the session. One shell at a time (another pod replaces it); it
  stays open across the cluster's pages and ends when leaving the cluster. A first version: dock, tabs and resizing
  come later.
- **Deviations from the reference:** ConfigMaps and Secrets are a table, not the reference's card grid; no Port forward row
  buttons yet; the shell is a fixed panel, not the reference's dock tab; logs open in a **Sheet** (container, lines, previous, timestamps, wrap, filter, download, Live polling)
  instead of the streaming bottom dock; Nodes, Namespaces and Events are read-only.

## Application page

Modelled on the usual GitOps application view; components in
`components/apps/detail/`, API `GET .../applications/{id}/resources` (spec
`docs/superpowers/specs/2026-11-12-application-resource-tree-design.md`).

- **Breadcrumb bar:** Applications / name, a filter that dims non-matching nodes, **Topology | Tree view**, the cluster
  and namespace (instead of the reference's project).
- **Actions** (shadcn `Button size="sm"`): Details (sheet: source, destination, secret groups, managed Secret, sync options, then the source
  form), **Plan** (the reference's Diff: a dry-run run; amber with a dot while changes are pending), **Apply** (Sync;
  filled while pending or never applied), History and rollback (dialog: runs, Rollback on earlier successful applies =
  apply with `fromRunId`), Uninstall, Forget / Delete, Refresh ▾ (refresh now, Live on / off).
- **Status columns:** App health (tree health), Sync status ("Synced to revision N" / OutOfSync from `sourceChanged`
  and `secretsChanged` / Not deployed; no Git, so no commit, author or comment), Last sync (newest apply run, ⋮ opens it).
- **Graph:** React Flow + ELK (layered, left to right; ELK loads on first use), cards as the reference (kind icon and
  short label, name, health, age, `rev:N`, pod status, ready), dashed smoothstep edges, toolbar Auto layout / zoom /
  zoom % = fit, dot background in theme tokens. The layout runs again only when the graph's shape changes (not on
  every 5 s poll). Scroll pans; Ctrl/Cmd + scroll and pinch zoom (Ctrl + wheel is handled by the page: React Flow
  scales it like a pinch, 10x on macOS). Card click = node sheet (Secrets open the Secret sheet); ⋮ = Details + the kind's actions.
- **Deviations:** sync icon only on the application's card (TimeOps knows sync per application, not per object yet);
  no "Sync Resource" per node (selective sync comes later); the reference's "Sync status" pill is the status column;
  the collapse tag works (hides children); ReplicaSet opens read-only. Controls follow the app's shadcn style instead
  of the mock's: uppercase pills → `Button`s, view switch → `Tabs`, filter → `InputGroup`, card chips → `ToneBadge`,
  one 6px radius ("Radius" above). Cards keep the name on its own line and put health and chips on the
  second line, so badge-sized chips never hide the name.

## List pages (Servers, Runs, cluster resources)

- The page takes the full height: title and toolbar stay put, only the table scrolls (sticky header), and the footer
  (count, rows per page, first / previous / next / last) sits flush at the bottom (`ListPage`, `DataListCard`,
  `TablePagination` in `components/shared/data-list.tsx`). On small screens the page scrolls as usual.
- **Deviation from the reference (a card):** the table is full width and borderless: a top border only, rows reach the page edges with the page padding inside the first / last cell, and the
  footer is a bar with a top border. The toolbar has no box around it.
- Toolbar: a search box (debounced 300 ms) and a status `Select` (Runs: also plan/apply), plus **Reset** while
  filtering. Column headers with an arrow sort (click: ascending → descending → default order). Search, filters,
  sort and page live in the URL (`?q=&status=&sortBy=&sortDesc=&page=&pageSize=`), so a link opens the same view;
  changing a filter or the sort goes back to page 1.
- The Api searches, filters, sorts and pages both lists; the browser only shows one page.
- Runs: the same selection and bulk delete (finished runs only: queued/running rows cannot be selected; their ⋯ menu
  offers **Cancel** instead of **Delete**). Deleting one run asks without typing (a run has no name).
- Servers: a checkbox column (header = every row on this page, with a "some" state). Selecting shows "N selected",
  **Clear** and **Delete (N)**; a row that leaves the screen (filter, search, page) leaves the selection, so a bulk
  delete never touches a row the user cannot see. Deleting several asks to type `delete N servers` and lists their
  names; one selected server uses the single delete dialog (type its name).
- **Type-to-confirm dialogs** (`ConfirmDialog`): the text to type is selectable and has a copy button next to it
  (copy only: the field is never filled for the user).

## Running a profile (plan first)

- **Run profile** (server detail) opens a **Sheet** (no separate Profiles page): left, a search box with "My profiles"
  (workspace) and "Templates"; right, a CodeMirror YAML editor (validated by the Api as you type; a syntax error's line
  is marked), the inputs form from the validated YAML, and the note "Do not put secrets in YAML — use a sensitive
  input". Buttons: **Plan** (primary), **Apply now**, **Add to workspace**, and for a workspace profile **Save** /
  **Delete** (type-to-confirm). Plan/Apply run the YAML shown, saved or not.
- A run page shows **View YAML** (the run's snapshot, read-only).
- A plan run's page lists each step with what would change (`would change: install: ufw`). Icons and counts read
  **would change** (yellow, `changed`) and **would run** (blue, `skipped`: cannot be predicted) instead of
  changed/skipped. A note that a plan is not a
  guarantee, and **Apply this plan**: it starts an apply with the same profile and inputs, or reopens the dialog
  prefilled when the plan had sensitive inputs (they are never stored, so they are asked again).

## Server terminal

- Opened from the **Terminal** item of a row's actions menu on `/servers` and the **Terminal** button in the server
  detail header; both go to `/servers/$serverId/terminal`.
- Page: back link to the server, title with a state badge (Connecting / Connected / Closed), `user@host:port`, the
  terminal filling the rest of the page; when closed, a bar with the reason and **Reconnect** (plus **Review server**
  when the host key changed).
- **Deviation from the reference:** the reference puts Terminal in the bottom dock. The server terminal is a page of
  its own because the user asked for one and a shell needs the full window; pod shells later can host the same
  `TerminalView` component.
- **Deviation:** the terminal uses fixed dark colours (`#09090b` background) in both themes instead of theme tokens:
  xterm.js needs concrete colours, and terminal programs assume a dark background.
