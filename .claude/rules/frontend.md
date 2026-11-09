---
paths:
  - "frontend/**"
---

# Frontend rules (`frontend/`)

English only, no i18n. Patterns follow the sibling project `/Users/dev/project-repos/NetClaw/frontend`.

## Stack

| Concern | Choice |
|---|---|
| Build | Vite 8, TypeScript 6 (strict), pnpm 10.34.9 (`packageManager` field) |
| Routing | TanStack Router, file-based (`src/routes/`, generated `src/routeTree.gen.ts`, committed) |
| Server state | TanStack Query |
| HTTP | axios instance in `src/lib/api.ts` (`baseURL: "/api"`) |
| Realtime | `@microsoft/signalr` via `createHubConnection` in `src/lib/signalr.ts` |
| UI | shadcn/ui with **Base UI** (`style: base-nova`, `@base-ui/react`), Tailwind v4, lucide icons, sonner |
| Forms | react-hook-form + zod (`@hookform/resolvers`) |
| Client state | zustand (`src/store/`) |
| Logs | xterm.js (ANSI output from provisioning/build runs) |

Not Radix: never add `radix-ui` or `@radix-ui/*`. Add shadcn components with `pnpm dlx shadcn@latest add <name>`.

TypeScript stays on 6.x until `typescript-eslint` and `openapi-typescript` support 7 (TS 7 has no JS API yet;
both tools crash with it). When moving to TS 7, switch linting to Oxlint + tsgolint. TanStack Table (v9) is added
only when a table is needed.

pnpm stays on 10.x: pnpm 11/12 ship a new native binary layout that older pnpm and corepack cannot switch to,
and installing them globally would rewrite other projects' lockfiles. Upgrade only together with the global pnpm.

## Layout

```
src/
  routes/          file routes; keep them thin, put page UI in components or pages
  components/ui/   shadcn components (generated, edit sparingly)
  components/      app shell and shared components
  services/api/    one service object per resource (`server-service.ts`)
  hooks/api/       one file of TanStack Query hooks per resource (`use-server.ts`) + `QUERY_KEYS`
  @types/          `api.gen.ts` (generated, never edit) and `common.ts` (envelope types)
  lib/             api.ts, api-response.ts, signalr.ts, utils.ts
  store/           zustand stores
```

## API types and calls

- Types come from the Api's OpenAPI document: `pnpm gen:api` (Api running) writes `src/@types/api.gen.ts` with
  **openapi-typescript** (types only). Never hand-write a type that the Api already describes.
- Services unwrap the `{ success, traceId, data }` envelope with `unwrapApiResponse`; errors are read with
  `getErrorMessage` (the global mutation error toast already uses it; opt out with `meta: { skipErrorToast: true }`).
- Mutations invalidate the query keys they affect in `onSuccess`.
- URLs are always relative (`/api/...`, `/hubs/...`). The same build runs behind the Vite proxy, the Api and the
  desktop shell.

## Realtime (SignalR)

- One hub per concern (e.g. `/hubs/runs`). Subscribe per object (`SubscribeRun(runId)`).
- Events carry a sequence number. On connect and on `onreconnected`: reload persisted state over REST, then apply
  only events with a higher sequence number. No event may be lost while disconnected.
- Hooks (e.g. `useRunStream(runId)`) write into the TanStack Query cache and close the connection on unmount.

## Auth

- Local/desktop mode: `useSessionStore().apiToken` is sent as `Authorization: Bearer` by axios and as
  `accessTokenFactory` by SignalR. No login screen.
- Server mode (later): same-origin cookie auth.

## Checks

```bash
cd frontend
pnpm install
pnpm dev          # Vite on :5173, proxies /api and /hubs to VITE_API_PROXY_TARGET (default http://localhost:5000)
pnpm lint && pnpm typecheck && pnpm build
pnpm exec prettier --check "src/**/*.{ts,tsx,css}"
```

`pnpm-workspace.yaml` sets `minimumReleaseAge: 1440` (versions must be at least 24 hours old). Do not add
`minimumReleaseAgeExclude` entries to get around it; pick an older version instead.
