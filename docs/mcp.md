# MCP server

TimeOps exposes a [Model Context Protocol](https://modelcontextprotocol.io) server so AI agents (Claude Code,
VS Code / Copilot, kagent, MCP Inspector) can call TimeOps tools. Status: **step 1**, sample tools only.

## Design

- **Project `backend/Src/TimeOps.Mcp`**: a library with the tools, the options and the key check. It may reference
  Application and Contracts only (none yet), never Infra or the Api. Tools call the same `IXxxService` interfaces as the
  endpoints, so they get tenant scoping, validation and errors for free.
- **Hosted by `TimeOps.Api` today**: `builder.Services.AddTimeOpsMcp(configuration)` + `app.MapTimeOpsMcp()`. One
  container, services already in DI. To run it as a host of its own later, create a web project that registers the
  database, Infra and Application the way the Api does and calls the same two methods. The tools do not change.
- **Transport**: Streamable HTTP at `POST /mcp`, stateless (`HttpServerSessionMode.Stateless`): no session kept in
  memory, any replica answers. SDK: `ModelContextProtocol.AspNetCore` 2.4.0.
- **Auth**: the MCP spec makes authorization optional; OAuth is not used. Step 1 uses one static key from
  configuration, sent as `Authorization: Bearer <key>` and compared in constant time. The scheme (`McpApiKey`) is
  separate from the session cookie: a cookie never reaches `/mcp` and the key never reaches `/api`. The key names no
  user, so MCP calls have no audit actor yet. **Personal access tokens replace it** (next step).
  Until then the key has no throttling or audit: keep `/mcp` off, or reachable only from trusted networks (not
  through a public ingress).

## Configuration

| Key | Default | Meaning |
|---|---|---|
| `Mcp:Enabled` | `false` | Off: `/mcp` is not mapped. |
| `Mcp:ApiKey` | none | Required when enabled, at least 32 characters (`openssl rand -base64 32`). A missing or short key stops the start. Never logged. |

Development: the template `backend/Src/TimeOps.Api/appsettings.Development.local.json.example` has the section (off).
Set it in your git-ignored `appsettings.Development.local.json` and restart the Api (the route is mapped at start):

```json
{ "Mcp": { "Enabled": true, "ApiKey": "<openssl rand -base64 32>" } }
```

## Tools

| Tool | Arguments | Result |
|---|---|---|
| `server_info` | none | `{ name, version, utcNow }` |
| `ping` | `message` | The message, unchanged |

Tools are static methods with `[McpServerTool(Name = ..., ReadOnly = true)]` and `[Description]` in
`TimeOps.Mcp/Tools/`, picked up by `WithToolsFromAssembly`. Tool names are constants on the tool class.

## Try it

```bash
cd backend && dotnet run --project Src/TimeOps.Api           # with Mcp settings above

# MCP Inspector: transport "Streamable HTTP", URL http://localhost:<port>/mcp, header Authorization: Bearer <key>
npx @modelcontextprotocol/inspector

# Claude Code
claude mcp add --transport http timeops http://localhost:<port>/mcp --header "Authorization: Bearer <key>"
```

## Next steps

1. **Personal access tokens**: per-user tokens (hashed, shown once, expiry, revoke, scopes), so tools act as the
   user with the user's roles, and audit entries name them. Replaces `Mcp:ApiKey`.
2. **Read-only tools**: application status, pods, events, pod logs (`IPodLogService`, tail capped), run logs.
   Never secret values (`IClusterSecretService.RevealAsync` is not a tool). Log output goes to an LLM provider:
   reading logs needs its own scope.
3. **Write tools** (apply, provision) only with a write scope, refused on `protected` environments.
