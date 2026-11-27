# MCP tools: applications and clusters (design, 2026-11-26)

**Status:** built 2026-11-26 (application tools, renames, cluster tools). Builds on access tokens (`2026-11-26-api-tokens-design.md`) and `docs/mcp.md`.

An agent connected to TimeOps should answer "what is wrong with application X?": find the application, see the health
of its objects and pods, read the failing pod's logs. Today it only has `server_info` and `list_workspaces`.

## Decisions

| Topic | Decision | Why |
|---|---|---|
| Tools | `list_applications`, `get_application_status`, `list_pods` (scope `mcp:read`), `get_pod_logs` (scope `mcp:logs`) | The smallest set for the loop: list → status → pods → logs |
| Choosing a pod | **The user chooses.** `list_pods(workspace, application)` returns the application's pods (name, status, ready, restarts, age, container names); `get_pod_logs` requires `pod` (the Kubernetes pod name). The instructions tell the agent to show the pods and ask which one when there are several (one pod: read it). A wrong pod name returns an error listing the valid pods | The user knows which pod matters; an agent picking by itself may read the wrong one silently |
| Logs scope | Stays separate from `mcp:read`; the create dialog **ticks Logs by default** (with its warning) | Logs are what applications print (tokens, personal data) and go to the LLM provider; status is metadata. Ticked by default so debugging works without a second token; untick for a public connector |
| Workspace argument | `workspace` = slug (from `list_workspaces`). A slug outside the token's workspaces gets the same error as an unknown one | No existence leak; one check in one place (`McpCaller.RequireWorkspaceAsync`) |
| Application argument | `application` = name or id. Names are not unique in a workspace (one per cluster + namespace): a name matching several returns an error listing them (id, cluster, namespace) so the agent retries with the id | Agents speak names; ids settle ambiguity |
| Log reach | `get_pod_logs` reads only pods **in the application's live tree** (`IAppResourceService.GetTreeAsync`); cluster and namespace come from the application | No reading of arbitrary or system pods; the agent never guesses a cluster. A cluster-wide log tool, if ever, gets its own scope |
| Log size | `tailLines` default 200, max 1000; `sinceMinutes` 1–43200; `previous` for the crashed container; output capped at 64 KiB (the end is kept, a first line says it was cut) | Fits an LLM context; the crash cause is at the end |
| Status content | Application (name, cluster, namespace, environment, revision, last apply), overall health, `truncated`, the last run (mode, status, finished, error message), and per object: kind, namespace, name, managed, health, message, ready, status, restarts, images. No uids, owners, ports | What diagnosis needs, nothing secret (the tree already carries no Secret / ConfigMap data or env values) |
| List content | Up to 100 applications (`search` matches name or namespace) with id, name, cluster, namespace, environment, chart, version, revision, last apply, and `total` | No live health here: it would read every cluster per call |
| Errors | Tool errors (`McpException`, `isError`): workspace not found / not allowed, application not found / ambiguous, pod not in the application, missing scope, and the services' messages (cluster unreachable…). Never a stack trace | The agent reads them and adapts |
| Audit | Not audited (reads), as on the UI's pod log and tree pages | Same rule as the rest of TimeOps |
| Instructions | `McpSetup.ServerInstructions` names the tools, the loop, and "several pods: ask the user which one" | The model plans with them |

## Components

| Where | What |
|---|---|
| `TimeOps.Mcp/McpCaller.cs` | `Task<Guid> RequireWorkspaceAsync(string slug, string scope, CancellationToken ct)`: scope check, slug → id (`IWorkspaceService.ListAsync`), access check |
| `TimeOps.Mcp/Tools/AppLookup.cs` | `Task<AppResponse> FindAsync(Guid workspaceId, string application, CancellationToken ct)` over `IAppService` (id → `GetAsync`, name → `ListAsync` exact match) |
| `TimeOps.Mcp/Tools/ApplicationTools.cs` | `list_applications`, `get_application_status` |
| `TimeOps.Mcp/Tools/PodTools.cs` | `list_pods` (Pod nodes of `IAppResourceService.GetTreeAsync`) and `get_pod_logs` over `IPodLogService.ReadAsync` |
| Frontend | `create-api-token-dialog.tsx` default scopes `[mcp:read, mcp:logs]` |

No new endpoint, table or service: the tools call the Application services the UI uses.

## Cluster tools (added 2026-11-26)

Application tools only see what TimeOps deployed. Most of a cluster is not (system pods, things installed by hand or
by other tools), so a user asking "get pods" on a cluster got nothing. The cluster tools read everything the cluster
pages of the UI show.

| Topic | Decision | Why |
|---|---|---|
| Names | Verb, then scope: application tools `list_applications`, `get_application_status`, **`list_application_pods`**, **`get_application_pod_logs`** (renamed from `list_pods`, `get_pod_logs`); cluster tools `list_clusters`, `list_cluster_resources`, `get_cluster_resource`, `list_cluster_events`, `get_cluster_pod_logs` | The name says whether it works on a TimeOps application or on the whole cluster |
| Reach | Cluster tools read any namespace and any kind of the catalog (pods, deployments, statefulsets, daemonsets, jobs, services, ingresses, configmaps, secrets, pvcs, nodes, namespaces, events), as the cluster pages do | A signed-in user already sees all of it in the UI; a token never exceeds its user. Same scopes: `mcp:read`, logs `mcp:logs` |
| Read only | No restart, scale, delete, edit or Secret reveal. Writes come later behind `mcp:write`, refused on protected environments | Mistakes by an agent must not change a cluster |
| Secrets | Secret detail: key names and sizes only (the service never returns values there); the YAML / reveal calls are not tools. The annotation `kubectl.kubernetes.io/last-applied-configuration` is dropped from every detail (it can hold a Secret's data) | Nothing secret reaches the LLM provider |
| `cluster` argument | Name or id (from `list_clusters`); the exact name wins, a case-insensitive match is used when unique, otherwise an error lists the ids | Names may differ only by case on Postgres |
| Lists | `list_cluster_resources(workspace, cluster, kind, namespace?, search?)`: at most 200 items (`search` matches name or namespace), with `total` (of the items read) and `truncated`; items are the cluster pages' summaries, except ConfigMaps (key names and sizes: values can be megabytes) and events (newest first). `kind` accepts the slug, a singular, the Kubernetes kind or a kubectl short name | Bounded context; agents send `pod` or `Deployment` |
| Size | A ConfigMap detail cuts each value at 4096 characters (marked); log tools keep the last 64 KiB | One call never floods the client |
| Events | `list_cluster_events(workspace, cluster, namespace?, object?)`, newest first, at most 200; `object` filters by the involved object's name | Events often hold the real cause (ImagePullBackOff, FailedScheduling, OOMKilled) |
| Logs | `get_cluster_pod_logs(workspace, cluster, namespace, pod, container?, tailLines, sinceMinutes?, previous)`: same limits as the application tool | One behaviour for both |
| Kind list | The MCP project declares the catalog slugs as constants (it may not reference `TimeOps.Kubernetes`); a test checks each one is accepted by the service | Keeps the dependency rule |
| Choosing tools | Descriptions start with "Use when…". Instructions: the user names an application → application tools; a pod, namespace, cluster or anything not in `list_applications` → cluster tools; unsure → `list_applications`, then `list_cluster_resources` with `search`. "Application not found" suggests the cluster tools; application results carry `cluster` and `namespace` to switch | The agent picks the right group without guessing |
