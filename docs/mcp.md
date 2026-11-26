# MCP server

TimeOps exposes a [Model Context Protocol](https://modelcontextprotocol.io) server so AI agents (Claude Code,
claude.ai connectors, VS Code / Copilot, kagent, MCP Inspector) can call TimeOps tools as a user. Status: **personal
access tokens built**; tools: `server_info`, `list_workspaces`.

## Design

- **Project `backend/Src/TimeOps.Mcp`**: the tools, the options and the token check. It references Application and
  Contracts only, never Infra or the Api. Tools call the same `IXxxService` interfaces as the endpoints, so they get
  tenant scoping, validation and errors for free.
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
- **Failed attempts**: per client IP, at most `Mcp:FailedAuthPerMinute` failed token checks per minute, then 429 with
  `Retry-After` until the minute ends. The IP is the connection's: behind a proxy (ingress, Cloudflare Tunnel, ngrok)
  every caller shares the proxy's IP, so one bad client can lock out the others until the host trusts the proxy's
  `X-Forwarded-For` (ASP.NET `ForwardedHeaders`, not configured yet).

## Configuration

| Key | Default | Meaning |
|---|---|---|
| `Mcp:Enabled` | `false` | Off: `/mcp` is not mapped. Restart the Api after changing it. |
| `Mcp:FailedAuthPerMinute` | `20` | 1–1000; failed token checks per client IP and minute before 429. |

## Tools

| Tool | Scope | Arguments | Result |
|---|---|---|---|
| `server_info` | any token | none | `{ name, version, utcNow }` |
| `list_workspaces` | `mcp:read` | none | `[{ id, slug, name }]`: the workspaces the token may use |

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

1. **Read-only tools**: application status, pods, events, pod logs (`IPodLogService`, tail capped; scope
   `mcp:logs`), run logs. Never secret values (`IClusterSecretService.RevealAsync` is not a tool).
2. **Trusted proxies** for the failed-attempt limit (`ForwardedHeaders`).
3. **Write tools** (apply, provision) only with a write scope, refused on `protected` environments.
4. OAuth authorization server for ChatGPT (tokens issued by it would be ordinary `api_tokens` rows).
