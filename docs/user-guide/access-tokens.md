# Access tokens (connect Claude and other AI agents)

An **access token** lets an AI agent use TimeOps **as you**, through TimeOps' MCP server: Claude Code, a claude.ai
connector (web, Desktop, mobile), VS Code / Copilot, kagent, MCP Inspector. Each token is limited to the
**workspaces** and **scopes** you choose and **expires** on its own. You can revoke it at any time.

The MCP server must be switched on by whoever runs TimeOps (`Mcp:Enabled = true`, see `docs/mcp.md`). Today the
agent can read your workspaces, applications (status, pods, logs) and clusters (any pod, deployment, service, event,
node… and pod logs, as the cluster pages show them). It only reads; it never changes, restarts or deploys anything,
and it never sees secret values.

## Create a token

1. Open **Settings**, tab **Access tokens**, and click **New token**.
2. **Name**: where you will use it, e.g. `Claude Code laptop`. Each active token has its own name.
3. **Expires in**: 7, 30, **90** (default), 180 or 365 days. There is no "never".
4. **Workspaces**: tick the workspaces the agent may see, or *All workspaces I can access*.
5. **Scopes**:
   - **Read** (`mcp:read`): workspaces, statuses, lists and events.
   - **Logs** (`mcp:logs`, ticked by default): pod logs. Log output goes to your AI provider: untick it for a token
     you give to a connector on the internet or to someone else.
6. Click **Create token**. The token (`tops_…`) is shown **once**: copy it now, or copy the ready-made Claude Code
   command from the same dialog.

## Use it

**Claude Code** (on your computer):

```bash
claude mcp add --transport http timeops https://<your-timeops>/mcp --header "Authorization: Bearer tops_…"
```

Start a new Claude Code session, run `/mcp`, and `timeops` is listed as connected.

**claude.ai connector** (web, Desktop, mobile): Settings → Connectors → *Add custom connector*.

- **URL**: `https://<your-timeops>/mcp`
- **Authentication**: **No sign-in** (with *Sign in now* the `Authorization` header is reserved for OAuth)
- **Request headers**: name `Authorization`, value `Bearer tops_…` (with `Bearer ` in front)

Claude connects from Anthropic's cloud, so `/mcp` must be reachable from the internet over HTTPS (port 443). Ask
whoever runs TimeOps; for a quick test a tunnel works (`cloudflared tunnel --url http://localhost:5000`).

**ChatGPT** only accepts OAuth and cannot use access tokens yet.

**Ask it**, for example: *"Why is n8n in the default workspace failing?"* The agent finds the application, checks its
status, lists its pods and asks you which pod (and container) to read before showing logs. *"Get the pods of
cluster tetst"* lists every pod of the cluster, TimeOps applications or not.

## Revoke

Click the bin icon on the token's row and confirm. Agents using it stop working at once. Revoked and expired tokens
stay in the list (greyed status) so you can see what existed; their names can be used again.

Resetting your password revokes **all** your tokens. System admins see every user's tokens in the *All users* tab
and can revoke any of them.

## Good practice

- One token per agent or machine, so you can revoke one without breaking the others.
- Few workspaces, few scopes, short expiry, especially for a connector reachable from the internet.
- A token that leaked: revoke it and create a new one. *Last used* shows whether it is still in use.
