# Task: Servers UI (list, add/edit dialog, detail)

You are building the **Servers** screens of TimeOps' React app (`frontend/`). **The backend is done**: build against
the real Api with the types generated from its OpenAPI document (`src/@types/api.gen.ts`). Do not mock servers:
remove `"servers"` from `MOCKED_RESOURCES` (`src/lib/env.ts`) and delete the server mock once the pages use the Api.

## Read first

- `AGENTS.md` (repo-wide rules) and `.claude/rules/frontend.md` (stack, layout, mocks, forms, auth).
- `docs/ui.md` (information architecture).
- API contract: `docs/api/servers.md`. Existing patterns to copy: `src/services/api/auth-service.ts` (service on the
  real Api), `src/hooks/api/use-server.ts` (query hooks + `QUERY_KEYS`), `src/routes/login.tsx`
  (form with shadcn `Field`, `FieldError`, `FieldSet disabled` while pending, `SubmitButton` with `Spinner`,
  Api errors mapped onto fields with `applyApiErrors`).
- Visual reference for the list: `/Users/dev/Downloads/kubelens---kubernetes-multi-cluster-dashboard-&-ide/src/components/timeops/TimeOpsServers.tsx`.

## Hard rules

- **Do not commit, amend or push.** Leave every change uncommitted; the owner reviews the diff.
- English only. shadcn on **Base UI** (no Radix; `render={<Link />}` instead of `asChild`). Add components with
  `pnpm dlx shadcn@latest add <name>` (answer "no" to overwrite prompts).
- Theme tokens only (`bg-card`, `text-muted-foreground`, `border`, `primary`, `success`, `warning`,
  `destructive`); no hard-coded hex or `slate-*`/`blue-*` colours from the mockup.
- Pages and hooks never import `src/mocks/`. Servers are not mocked (the Api exists).
- Forms: react-hook-form + zod, shadcn `Field`/`FieldLabel`/`FieldError`/`FieldDescription`, `FieldSet disabled`
  while a call runs, submit button `size="lg"` with `Spinner` (reuse `components/auth/submit-button.tsx` or move it
  to `components/shared/`).
- Mutations invalidate the server query keys in `onSuccess`.
- Done = `pnpm lint && pnpm typecheck && pnpm build && pnpm exec prettier --check "src/**/*.{ts,tsx,css}"` pass,
  and you checked the three screens in the browser against the running Api
  (`cd backend && ~/.dotnet/dotnet run --project Src/TimeOps.Api --launch-profile http`, then `pnpm dev`) with the
  Docker SSH server below.

## Types (generated — never hand-write them)

`pnpm gen:api` (Api running) already wrote them to `src/@types/api.gen.ts`. Alias them in
`src/@types/models/server.ts` and replace the old hand-written `Server` model and its users (overview page,
mocks, status badges):

```ts
import type { components } from "@/@types/api.gen"
type S = components["schemas"]

export type ServerStatus = S["ServerStatus"]            // "unverified" | "ready" | "warning" | "unreachable"
export type AuthMethod = S["AuthMethod"]                // "password" | "ssh_key"
export type ConnectionFailure = S["ConnectionFailure"]  // "unreachable" | "timeout" | "auth_failed" | "host_key_changed" | "unsupported_os"
export type ServerSummary = S["ServerSummaryResponse"]  // list row; metrics null until the first sample
export type ServerDetail = S["ServerDetailResponse"]    // + credential, hostKey (+trustedAt), facts, metricsHistory (oldest first)
export type ServerFacts = S["ServerFactsResponse"]
export type ServerMetrics = S["ServerMetricsResponse"]
export type ServerAuth = S["ServerAuth"]                // { method: "password", password } | { method: "ssh_key", privateKey, passphrase }
export type TestConnectionRequest = S["TestConnectionRequest"]
export type TestConnectionResponse = S["TestConnectionResponse"]
export type CreateServerRequest = S["CreateServerRequest"]
export type UpdateServerRequest = S["UpdateServerRequest"]
export type UiSettings = S["UiSettingsResponse"]
```

Shapes worth knowing (see `docs/api/servers.md` for the full contract):

- `TestConnectionRequest`: `{ serverId: string | null, host, port, username, auth: ServerAuth | null }`.
  `auth: null` + `serverId` = test with the server's stored credential (edit dialog, "keep current credential").
- `TestConnectionResponse` is **flat**, always HTTP 200: `{ ok, failure, message, hostKey, facts, latencyMs }`;
  when `ok` is false, `failure` + `message` are set and `hostKey` may be set (e.g. `auth_failed`,
  `host_key_changed`); when `ok` is true, `hostKey`, `facts`, `latencyMs` are set.
- `arch` is a string (`"amd64"`, `"arm64"`, or whatever the machine reports).
- Always send `method` first in `auth` objects (`{ method: "ssh_key", privateKey, passphrase }`).

## Endpoints

Workspace scoping: the app has no workspace switcher yet. Add `useWorkspaceId()` (in `src/hooks/`) that loads
`GET /v1/workspaces` once and returns the `default` workspace's id (TODO comment: switcher later); every server
service method takes `workspaceId` first.

| Method | Route | Body → result |
|---|---|---|
| GET | `/v1/workspaces/{ws}/servers` | `ServerSummaryResponse[]` |
| GET | `/v1/workspaces/{ws}/servers/{id}` | `ServerDetailResponse` |
| POST | `/v1/workspaces/{ws}/servers/test-connection` | `TestConnectionRequest` → `TestConnectionResponse` |
| POST | `/v1/workspaces/{ws}/servers` | `CreateServerRequest` → `ServerDetailResponse` |
| PUT | `/v1/workspaces/{ws}/servers/{id}` | `UpdateServerRequest` → `ServerDetailResponse` |
| DELETE | `/v1/workspaces/{ws}/servers/{id}` | 204 |
| GET | `/v1/settings/ui` | `UiSettingsResponse` |

Responses use the `{ success, traceId, data }` envelope (`unwrapApiResponse`); errors use the standard error
envelope. Error codes the dialog must handle (branch on `error.code`, show `error.message`):

| Code | Status | Where to show it |
|---|---|---|
| `VALIDATION_FAILED` | 400 | under the fields in `details` (`name`, `host`, `port`, `username`, `auth.password`, `auth.privateKey`, `credentialName`) |
| `SERVER_INVALID_KEY` | 400 | under the private key (`details["auth.privateKey"]`) |
| `SERVER_NAME_TAKEN` | 409 | under **Name** |
| `SERVER_CREDENTIAL_NAME_TAKEN` | 409 | under **Credential name** |
| `SERVER_HOST_KEY_MISMATCH` | 409 | dialog alert: the key changed since the test → reset the test result |
| `SERVER_CONNECTION_FAILED` | 502 | dialog alert (message says why: unreachable, timeout, authentication) |
| `SERVER_UNSUPPORTED_OS` | 400 | dialog alert |
| `SERVER_NOT_FOUND` | 404 | detail page empty state |

`applyApiErrors` (`src/components/auth/form-errors.ts`) handles `details`; extend it (or wrap it) to map the 409
name codes onto their fields.

**Trying it locally:** a real SSH server in Docker (Alpine, so its status is `warning` "not supported by the
built-in profiles"; Ubuntu/Debian are `ready`):

```bash
docker run -d --name timeops-sshd-test -p 2222:2222 -e PUID=1000 -e PGID=1000 \
  -e PASSWORD_ACCESS=true -e USER_NAME=deploy -e USER_PASSWORD='Deploy-Passw0rd!' \
  lscr.io/linuxserver/openssh-server:latest
# Add server: host localhost, port 2222, user deploy, password Deploy-Passw0rd!
# Wrong password → auth_failed; port 2299 → unreachable.
```

## Polling

`useGetUiSettings()` reads `/v1/settings/ui` (staleTime: Infinity). List and detail queries use
`refetchInterval: (settings?.serverMetricsRefreshSeconds ?? 30) * 1000`, and keep the previous data while
refetching (no skeleton flash).

## Screen 1: Server list (`/servers`)

Port the mockup's layout element by element with theme tokens:

| Mockup | TimeOps |
|---|---|
| Title "Servers Infrastructure" + count pill | "Servers" + `{n} servers` pill |
| Subtitle | "Machines TimeOps manages over SSH." |
| Search input (hostname, IP) | same; filters name, host, OS client-side |
| "Add Server" primary button | opens the Add server dialog |
| Column Server Name with server icon | same; name links to `/servers/$serverId` |
| Column Provider & Region | **OS & arch** (`os`, `arch` below in small text; "—" when unknown) |
| Column IP Address | `host:port` (port hidden when 22), mono |
| Column Status (dot + label, pulsing for warning) | `ServerStatus`: ready = success, warning = warning (pulse), unreachable = destructive, unverified = muted; tooltip shows `statusReason` |
| Column CPU Utilization (value + thin bar, warning colour > 80 %) | same from `metrics.cpuPercent` |
| Column Memory (%) | same bar style, `memoryUsedBytes / memoryTotalBytes` |
| — | **add Disk** column, same bar style |
| Column Uptime | from `metrics.uptimeSeconds` ("12d 4h") |
| Column Assigned Cluster | **removed for now** (cluster membership is not in this API yet) |
| Column "SSH Console" button | **replaced** by a row actions menu (⋯): Edit, Delete (no web terminal yet) |

Also: empty state ("No servers yet" + Add server button), loading skeleton, "metrics pending" text when
`metrics` is null, a small "updated 12 s ago" from the newest `sampledAt`.

## Screen 2: Add / Edit server dialog (shadcn `Dialog`)

Same component for both; title "Add server" / "Edit server".

1. **Name**; **Host** + **Port** (default 22) on one row; **Username** (default `root` placeholder).
2. **Authentication** as shadcn `Tabs`: *Password* (password input with show/hide) | *SSH key* (private key
   `Textarea` with mono font, max height + scroll, "Load from file" button reading a local file into the textarea,
   optional **Passphrase**).
   - Edit mode: a "Keep current credential" checkbox (checked by default, shows `credential.keyFingerprint` or
     "password"); unchecking reveals the tabs. Sends `auth: null` when kept.
   - Optional "Save as reusable credential" + name field → `credentialName` (create only; `null` otherwise).
3. **Test connection** button (outline, with spinner while running). Result panel inline:
   - ok → success style, "Connected in {latencyMs} ms · Ubuntu 24.04 · amd64", the host key
     (`algorithm` + `fingerprint` in mono) and a required checkbox "I trust this host key".
   - failure → destructive style with `message`; for `host_key_changed` show old (`server.hostKey`) vs new
     (`hostKey`) fingerprint and warn.
4. Footer: **Cancel**, **Save** (`size="lg"`). Save is enabled only when the last test succeeded, the host key is
   trusted, and host/port/username/auth have not changed since that test (editing them resets the test).
   Save sends `trustedHostKeyFingerprint` from the test result.
5. While saving: `FieldSet disabled`, spinner on Save. Api field errors land under their fields.
6. On success: close, toast "Server added" / "Server updated", invalidate list + detail.

Validation (zod): name 1–200, host 1–255, port 1–65535, username 1–100, password required on the password tab,
private key required on the SSH key tab.

## Screen 3: Server detail (`/servers/$serverId`)

- Header: name, status badge (with `statusReason`), `username@host:port` mono, actions **Edit** (opens the
  dialog) and **Delete** (confirm dialog: "Delete {name}? TimeOps stops managing it; nothing on the machine is
  changed." → navigate to `/servers`).
- Metric cards (reuse `components/shared/metric-card.tsx` if it fits): CPU %, Memory used/total, Disk used/total,
  Load (1/5/15), Uptime. "metrics pending" state when null.
- Charts from `metricsHistory`: CPU % and Memory % over time (sparklines or small area charts; keep it light, no
  new heavy chart library without asking).
- **System** card from `facts`: hostname, OS + version, kernel, arch, CPU model × cores, total RAM, total disk,
  k3s version, Docker version ("not installed" when null), "gathered {ago}".
- **Connection** card: auth method, credential name or "private", key algorithm + fingerprint, host key algorithm +
  fingerprint, trusted at, last connected.
- Polls like the list. 404 → "Server not found" empty state with a link back.

## Out of scope

Reusable credential picker, web SSH terminal, cluster membership, provisioning actions.
