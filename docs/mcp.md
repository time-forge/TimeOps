# MCP server

TimeOps exposes a [Model Context Protocol](https://modelcontextprotocol.io) server so AI agents (Claude Code,
claude.ai connectors, VS Code / Copilot, kagent, MCP Inspector) can call TimeOps tools as a user. Status: **personal
access tokens built**; read-only tools for applications and clusters (spec
`docs/superpowers/specs/2026-11-26-mcp-app-tools-design.md`).

## Design

- **Project `backend/Src/TimeOps.Mcp`**: the tools, the options and the token check. It references Application and
  Contracts only (and `ClientAddress` of `Core/TimeOps.Security`, through Application), never Infra or the Api. Tools
  call the same `IXxxService` interfaces as the endpoints, so they get tenant scoping, validation and errors for free.
- **Hosted by `TimeOps.Api` today**: `builder.Services.AddTimeOpsMcp(configuration)` + `app.MapTimeOpsMcp()`. One
  container, services already in DI. To run it as a host of its own later, create a web project that registers the
  database, Infra and Application the way the Api does and calls the same two methods. The tools do not change.
- **Transport**: Streamable HTTP at `POST /mcp`, stateless (`HttpServerSessionMode.Stateless`): no session kept in
  memory, any replica answers. SDK: `ModelContextProtocol.AspNetCore` 2.4.0.
- **Auth**: personal access tokens (`docs/superpowers/specs/2026-11-26-api-tokens-design.md`, endpoints in
  `docs/api/auth.md`). A user creates one in **Settings → Access tokens** and the client sends
  `Authorization: Bearer tops_…`. Scheme `ApiToken` (`IApiTokenAuthenticator`): the request runs as the token's user
  (roles included, audit names the user), narrowed to the token's scopes (`mcp:read`, `mcp:logs`) and workspaces
  (`McpCaller`). The session cookie never reaches `/mcp`, and a token never reaches `/api`. OAuth is not used (the MCP
  spec makes authorization optional).
- **Failed attempts**: per client IP (IPv6 per /64, IPv4-mapped addresses as IPv4, like the sign-in limit), at most
  `Mcp:FailedAuthPerMinute` failed token checks per minute, then 429 with `Retry-After` until the minute ends. The IP
  is the client's when the Api trusts the proxy's `X-Forwarded-For` (`Network:TrustedProxies`,
  [Behind a proxy](releases.md#behind-a-proxy)); without it, behind a proxy every caller shares the proxy's IP and one
  bad client can lock out the others.

## Configuration

| Key | Default | Meaning |
|---|---|---|
| `Mcp:Enabled` | `false` | Off: `/mcp` is not mapped. Restart the Api after changing it. |
| `Mcp:FailedAuthPerMinute` | `20` | 1–1000; failed token checks per client IP and minute before 429. |

Turning it on: in development `"Mcp": { "Enabled": true }` in your `appsettings.json`; in Docker `-e Mcp__Enabled=true`;
on Kubernetes the commented `Mcp__Enabled` entry in `deploy/k8s/timeops.yaml`.

## Tools

All tools are read-only. Two groups, named by what they work on:

| Tool | Scope | Arguments | Result |
|---|---|---|---|
| `server_info` | any token | none | `{ name, version, utcNow }` |
| `list_workspaces` | `mcp:read` | none | `[{ id, slug, name }]`: the workspaces the token may use |
| **Applications** (deployed by TimeOps) | | | |
| `list_applications` | `mcp:read` | `workspace`, `search?` | Up to 100 applications: id, name, cluster, namespace, environment, chart, version, revision, last apply; `total` |
| `get_application_status` | `mcp:read` | `workspace`, `application` (name or id) | Live health, every object (kind, health, status, ready, restarts, images), last run |
| `list_application_pods` | `mcp:read` | `workspace`, `application` | The application's pods: name, namespace, status, ready, restarts, health, age, containers, init containers |
| `get_application_pod_logs` | `mcp:logs` | `workspace`, `application`, `pod`, `container?`, `tailLines` (200, max 1000), `sinceMinutes?`, `previous` | Log text, at most 64 KiB (the end) |
| **Clusters** (everything on a cluster) | | | |
| `list_clusters` | `mcp:read` | `workspace` | id, name, status, Kubernetes version, nodes, applications |
| `list_cluster_resources` | `mcp:read` | `workspace`, `cluster`, `kind`, `namespace?`, `search?` | One kind (pods, deployments, statefulsets, daemonsets, jobs, services, ingresses, configmaps, secrets, pvcs, events, nodes, namespaces; singular, Kubernetes kind and kubectl short names accepted), at most 200, as on the cluster pages; ConfigMaps and Secrets: key names and sizes only; events newest first |
| `get_cluster_resource` | `mcp:read` | `workspace`, `cluster`, `kind`, `name`, `namespace?` | Labels, annotations (no last-applied), owner, application, events; Secrets: key names and sizes only; ConfigMap values cut at 4096 characters. `namespace` required except for nodes and namespaces |
| `list_cluster_events` | `mcp:read` | `workspace`, `cluster`, `namespace?`, `object?` | Events, newest first, at most 200 |
| `get_cluster_pod_logs` | `mcp:logs` | `workspace`, `cluster`, `namespace`, `pod`, `container?`, `tailLines`, `sinceMinutes?`, `previous` | Log text, at most 64 KiB (the end) |

`workspace` is a slug from `list_workspaces`; a slug the token may not use gets the same error as an unknown one.
Names (applications, clusters) can be given in any case or as ids; an ambiguous application name returns the matching
ids. Application pod tools read only that application's pods; cluster tools read any pod, as the cluster pages do (a
token never exceeds its user). Neither group picks a pod or container by itself: the agent lists them and asks.
Descriptions start with "Use when…" and the instructions give the rule: an application name → application tools; a
cluster, namespace, pod or anything not in `list_applications` → cluster tools. Failures are tool errors with a message.

Every client receives the **server instructions** at connection (`McpSetup.ServerInstructions`): what TimeOps is,
that workspaces are projects, that tools are read-only. Keep them in step when tools are added. There is no `ping`
tool: the protocol has its own `ping` request.

Tools are static methods with `[McpServerTool(Name = ..., ReadOnly = true)]` and `[Description]` in
`TimeOps.Mcp/Tools/`, picked up by `WithToolsFromAssembly`. Tool names are constants on the tool class. A tool checks
its scope with `McpCaller.RequireScope` and filters workspaces with `McpCaller.CanAccess`.

## Connect a client

Create a token in **Settings → Access tokens** (the value is shown once), then:

```bash
# Claude Code
claude mcp add --transport http timeops https://<timeops>/mcp --header "Authorization: Bearer tops_…"

# MCP Inspector: transport "Streamable HTTP", URL https://<timeops>/mcp, header Authorization: Bearer tops_…
npx @modelcontextprotocol/inspector
```

**claude.ai custom connector** (web, Desktop, mobile): Settings → Connectors → Add custom connector, URL
`https://<timeops>/mcp`, Authentication **No sign-in**, Request header `Authorization` = `Bearer tops_…`. Claude
connects from Anthropic's cloud: `/mcp` must be reachable over public HTTPS on port 443. Exposing it is the operator's
choice; expose only `/mcp` where possible and give such tokens few workspaces, few scopes and a short expiry.
**ChatGPT** offers only OAuth and cannot use access tokens yet.

## Next steps

1. **More read-only tools**: run logs, servers. Never secret values (`IClusterSecretService.RevealAsync` is not a tool).
2. **Write tools** (apply, provision) only with a write scope, refused on `protected` environments.
3. OAuth authorization server for ChatGPT (tokens issued by it would be ordinary `api_tokens` rows).
