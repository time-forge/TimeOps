---
paths:
  - "frontend/**"
---

# Frontend rules (`frontend/`)

English only, no i18n.

## Stack

| Concern | Choice |
|---|---|
| Build | Vite 8, TypeScript 6 (strict), pnpm 10.34.9 (`packageManager` field) |
| Routing | TanStack Router, file-based (`src/routes/`, generated `src/routeTree.gen.ts`, committed) |
| Server state | TanStack Query |
| HTTP | axios instance in `src/lib/api.ts` (`baseURL: "/api"`) |
| Realtime | `@microsoft/signalr` via `createHubConnection` in `src/lib/signalr.ts` |
| UI | shadcn/ui with **Base UI** (`style: base-nova`, `@base-ui/react`), Tailwind v4, lucide icons, sonner |
| Forms | react-hook-form + zod (`@hookform/resolvers`), laid out with shadcn `Field` (`FieldSet disabled` while pending, `FieldError` per input; Api `details` mapped onto fields), submit button with `Spinner` |
| Client state | zustand (`src/store/`) |
| Logs | xterm.js (ANSI output from provisioning/build runs) |
| Graphs | `@xyflow/react` (React Flow) + `elkjs` (layered layout, loaded with `import()` on first use: ~450 KB gzip) for the application graph |

Not Radix: never add `radix-ui` or `@radix-ui/*` as a dependency or import them. (`cmdk`, used by the shadcn
Command component, pulls `@radix-ui/react-dialog` transitively; that is accepted.) Add shadcn components with
`pnpm dlx shadcn@latest add <name>`; components in the Base UI style use `render={<Link … />}` instead of `asChild`.

TypeScript stays on 6.x until `typescript-eslint` and `openapi-typescript` support 7 (TS 7 has no JS API yet;
both tools crash with it). When moving to TS 7, switch linting to Oxlint + tsgolint. TanStack Table (v9) is added
only when a table is needed.

pnpm stays on 10.x: pnpm 11/12 ship a new native binary layout that older pnpm and corepack cannot switch to,
and installing them globally would rewrite other projects' lockfiles. Upgrade only together with the global pnpm.

## Layout

```
src/
  routes/              file routes: global pages, clusters/$clusterId/* (layout validates `?ns=`)
  config/navigation.ts global and cluster menus (docs/ui.md); add a page here and it appears in sidebar + ⌘K; a runtime's
                       page goes in its section (`runtime`), so the workspace's runtime mode hides it with the section
  components/ui/       shadcn components (generated, edit sparingly)
  components/layout/   app shell: header, context switcher, namespace select, sidebar, command menu
  components/shared/   page header, metric card, status badges, query/empty states
  services/api/        one service per resource (HTTP)
  hooks/api/           one file of TanStack Query hooks per resource (`use-server.ts`) + `QUERY_KEYS`
  @types/              `api.gen.ts` (generated), `common.ts` (envelope), `models/` (temporary hand-written models)
  lib/                 api.ts, api-response.ts, signalr.ts, format.ts, utils.ts
  store/               zustand stores (ui)
  test/                shared by the tests: setup.ts, render.tsx (see "Tests")
```

## Data: always the real Api

- **No mock layer** (removed 2026-12-07, unused since the cluster mocks went on 2026-11-10): every service calls the
  Api, auth included. The Api must run during
  frontend development (`dotnet run --project Src/TimeOps.Api`, SQLite; once per machine a master key in the
  git-ignored `backend/Src/TimeOps.Api/appsettings.json`, copied from `appsettings.Sample.json`; the Api's start error says how). A "no login" mode, if ever
  needed, is an Api setting, never a frontend flag.
- A page for an endpoint that does not exist yet waits for the endpoint; no mock services or fake data in `src/`.
- When an endpoint ships: generate types (`pnpm gen:api`) and alias them in `src/@types/models/`.

## API types and calls

- `ResourceKind` = the cluster pages with a list; `CatalogKind` = every slug of the Api's catalog (adds kinds shown
  only as an object, e.g. `replicasets` from an application's tree). Detail, YAML and object actions take `CatalogKind`.
- Types come from the Api's OpenAPI document: `pnpm gen:api` (Api running) writes `src/@types/api.gen.ts` with
  **openapi-typescript** (types only). Never hand-write a type that the Api already describes.
- Services unwrap the `{ success, traceId, data }` envelope with `unwrapApiResponse`; errors are read with
  `getErrorMessage`.
- **Action errors toast globally, queries never do.** `MutationCache.onError` in `main.tsx` shows one toast per failed
  mutation (`actionErrorToast`, `lib/action.ts`); 401 is skipped (redirect to login). Queries show their error in the
  page (`QueryState`). Every mutation hook takes a trailing `options?: ActionOptions` and passes `meta: options?.meta`;
  the page decides, never the hook: `{ meta: { skipErrorToast: true } }` when it shows the error itself (form field,
  editor, dialog), `{ meta: { errorMessage: "…" | (e) => "…" } }` to replace the text. `meta` is typed
  (`ActionMeta` via `Register`, `@types/react-query.d.ts`). The global handler runs before the hook's and the
  call's `onError`, so per-call suppression must go through `meta`, not `onError`.
- Mutations invalidate the query keys they affect in `onSuccess`.
- Risky actions go through `components/shared/confirm-dialog.tsx` (`ConfirmDialog`). Deleting a resource is
  `destructive` with `confirmText` = the resource's name (type-to-confirm, GitHub-style); low-risk confirmations
  leave `confirmText` unset. The text to type is selectable and has a copy button (copy only, never auto-filled).
- Copy to clipboard through `useCopy()` (`hooks/use-copy.ts`: `copied` state for the icon, a toast when the browser
  blocks the clipboard; on plain HTTP, where the Clipboard API does not exist, it copies through a hidden textarea).
- **Page titles are `PageHeader`** (`components/shared/page-header.tsx`: `title`, `icon?`, `meta`, `description`,
  `actions`, `toolbar` (a search box or filters under the title, part of the header), `sticky` (stays at the top while
  the page scrolls as usual; it covers the page's `px-6 pt-5` padding)), never a hand-written `<h1>` block; any other
  block that sticks while the page scrolls (a detail page's header card and tabs) is `StickyTop`
  (`components/shared/sticky-top.tsx`, `padding="list" | "detail"`, classes in `lib/sticky.ts`), never its own
  `sticky top-0` classes; a list's count is `<PageCount>` in `meta`. List pages pass
  `divider={false}` (the table's top border is the only line). Detail pages with a back link and status still
  build their own header.
- **Page tabs are `PageTabs`** (`components/shared/page-tabs.tsx`: `value`, `onValueChange`, `tabs`), never a
  hand-assembled `Tabs` + `TabsList variant="line"`; the tab is in the URL (`?tab=`, zod `validateSearch`). The
  underline colour (primary) is set once in `components/ui/tabs.tsx`.
- **A card header's link or button goes in `CardAction`** (title left, action right). `CardHeader` is a grid, so
  `flex-row justify-between` on it does nothing and the action wraps under the title.
- **Loading state of a table or a grid of cards is `LoadingSkeleton`** (`components/shared/loading-skeleton.tsx`):
  `type="table"` renders rows inside `<TableBody>` (`columns` = the header's count; `actions` for a trailing actions
  column, `selectable` for a leading checkbox, `cellClassName` to match the cells' padding, `twoLineName` for a name with
  a subline); `type="grid"` renders cards (`items`, `columns`). Never a hand-made `animate-pulse` row or one bar across
  the table.
- **List pages** use `ListPage` / `DataListCard` / `TablePagination` (`components/shared/data-list.tsx`): full
  height, full-width borderless table (`DataListCard` bleeds to the page edges; no card border), sticky header
  (`STICKY_HEADER`, `Table containerClassName`), pagination footer flush at the bottom; search, filters and page in
  the URL (`validateSearch` with zod, `PAGE_SIZES` from `lib/data-list.ts`). Bulk selection uses `useRowSelection`
  (only visible rows stay selected); a bulk delete is `destructive` with `confirmText` = `delete N <resources>`.
  Lists are searched, filtered, sorted and paged by the Api (`PagedResponse<T>`, `?page&pageSize&search&sortBy&sortDesc`):
  the search box uses `useDebouncedSearch`, sortable columns `SortableHead`.
  **Exceptions: the Files page** (`/files/$serverId`: a whole folder, capped, worked on in the browser; the folder stays out
  of the URL) **and cluster resource pages** (`/clusters/$clusterId/<kind>`). The Kubernetes API cannot search or sort, so
  the Api returns the whole list (capped, `truncated`) and the page searches, sorts and pages it in the browser with
  the same components (`components/cluster-resources/`). They poll (`refetchInterval`, paused by the page's Live
  toggle) instead of using SignalR. Bulk delete there has no batch endpoint: `useDeleteResources` sends one `DELETE`
  per row (`mapSettledLimited`, `lib/async.ts`, 5 at a time) with the row's `uid`, and reports one toast.
- **Action icons come from the registry** `components/shared/icons.tsx` (`ICONS`, `<Icon name="edit" />`), never
  imported from `lucide-react` in pages: changing an icon, or the icon library, happens there only. Buttons showing
  only an icon are `<IconButton icon="delete" label="Delete db" tone="danger" />` (`components/shared/icon-button.tsx`):
  `label` is the accessible name and the tooltip. Dropdown triggers keep `render={<Button size="icon-sm" … />}` (Base
  UI) with `<Icon name="more" />` inside. Decorative kind / navigation icons (`config/navigation.ts`, page titles) may
  still import lucide directly. Every clickable control shows a pointer (`index.css`; Tailwind v4 defaults buttons to
  `cursor: default`).
- **Colours come from the theme tokens** in `src/index.css` (`bg-card`, `text-success`, `border-info/30`, …), never
  Tailwind palette classes or hex values in components: both themes must work. Libraries that need concrete colours
  (xterm, CodeMirror, sonner) read `useThemeStore((s) => s.theme)`. Exceptions: the interactive terminal (always
  dark, `docs/ui.md`), and colours **people pick for their own labels** (environments): `ColorPicker`
  (`components/shared/color-picker.tsx`) offers theme tones (default) or a `#rrggbb`, and a picked hex reaches the UI
  only through `hexBadgeStyle` (`lib/color.ts`, mixed with theme tokens so it reads in both themes). `UserAvatar` uses the same with
  `hexOf(user.id)`: a fixed colour per user, never a random one.
- **Text:** three colour tiers (`docs/ui.md`): `foreground` values, `subtle-foreground` secondary data, `muted-foreground`
  labels / times / hints only. Page `<h1>` uses `text-page-title`; no text below `text-xs` (12px) outside the application graph (`docs/ui.md`).
- **Control height is `--control-height`** (`h-control`, `docs/ui.md` "Principles"): never set `h-7` / `h-8` on a Button,
  Input, Select or InputGroup; change the token instead.
- **Controls are shadcn components, radius comes from the scale** (`docs/ui.md` "Principles"): never hand-write a
  button, pill, segmented switch, chip or skeleton; use `Button` (variants for meaning, token classes for a state
  colour), `Tabs`, `InputGroup`, `Badge` / `ToneBadge`, `Skeleton`, and do not override their radius. **Every
  component has the same 6px radius** (`--radius`; `rounded-md` / `-lg` / `-xl` / `-control` are aliases): hand-drawn
  shapes use `rounded-lg`, dots / avatars / pills `rounded-full`. Outside
  `components/ui/` never use `rounded` (4px), `rounded-sm`, `rounded-2xl`+ or `rounded-[…]`. Ports of a mockup follow
  this too; name the difference in `docs/ui.md`.
- URLs are always relative (`/api/...`, `/hubs/...`). The same build runs behind the Vite proxy, the Api and the
  desktop shell.

## Realtime (SignalR)

- One hub per concern (e.g. `/hubs/runs`). Subscribe per object (`Subscribe(workspaceId, runId, afterSeq)`).
- Events carry a sequence number. On connect and on `onreconnected`: subscribe, **then** reload persisted state over
  REST (lines and the object itself), and keep items by sequence (dedupe + sort), so nothing is lost or doubled
  (`hooks/use-run-log.ts`). Remote text written to a read-only xterm (run logs) goes through `logLineForDisplay`
  (`lib/terminal-output.ts`: colours only).
- Exception: the interactive terminal (`components/terminal/terminal-view.tsx`, `hooks/use-terminal.ts` with a
  server or pod `TerminalTarget`, `/hubs/terminal`; server page and pod shell panel) writes output as-is, because `vim`/`top` need cursor control. It has no sequence numbers and no
  reattach: a dropped connection ends the session (`docs/api/terminal.md`).
- Every interactive terminal is one `TerminalPanel` (`components/terminal/terminal-panel.tsx`: header with the state
  badge, connecting overlay, closed bar with Reconnect + `closedActions`); never a hand-built frame around `TerminalView`.
  The panel never picks its size: the caller passes it in `className` (`flex-1` to fill the page, `h-[45vh]`, fixed…).
- Hooks (e.g. `useRunStream(runId)`) write into the TanStack Query cache and close the connection on unmount.

## Auth

- Every host (web, desktop) uses the same-origin session cookie (`timeops.auth`, over HTTPS `__Host-timeops.auth`; HttpOnly, SameSite=Strict) set by
  `/api/v1/auth/login` or `/setup`. axios and SignalR send it automatically; there is no bearer token. API:
  `docs/api/auth.md`.
- App pages live under the pathless layout `routes/_app.tsx`; its `beforeLoad` sends the user to `/setup` while no
  user exists, and to `/login?redirect=<href>` without a session. `/login` and `/setup` render outside the shell.
- After login, navigate only through `safeRedirect` (`src/lib/redirect.ts`): relative paths only, no open redirect.
- A 401 from any non-auth request (session expired) clears the query cache and goes to `/login?redirect=...`
  (`onUnauthorizedResponse` in `src/lib/api.ts`, wired in `main.tsx`); 401s never show an error toast.
- Auth queries (`meQuery`, `setupStatusQuery` in `hooks/api/use-auth.ts`) never retry.
- **The UI does not check workspace permissions** (decided 2026-12-16): no hiding or disabling by role, so there is no second
  copy of the rules to drift from the Api. The Api refuses (403 `WORKSPACE_PERMISSION_REQUIRED`) and the page shows its
  message: the global toast, or inline where `skipErrorToast` is set. Installation-wide admin pages keep `isSystemAdmin`.

## Security

`secure-coding.md` applies: the form checks for a quick message at the field, the Api checks again. A rule mirrored from the Api
lives in `src/lib/`, names the Api rule in a comment and is tested with the same hostile values (`app-form.test.ts`).

## Tests

Vitest + jsdom + Testing Library (`pnpm test`, config in `vitest.config.ts`).

- **A test sits next to the file it tests** (`two-factor.ts` → `two-factor.test.ts`). In `src/routes/` its name starts with
  `-` (`-login.test.tsx`), otherwise the router makes a page of it.
- `src/test/` holds only what tests share. `render.tsx`: `renderWithQuery`, `renderHookWithQuery`, `renderRoute` (one page
  alone, a new `QueryClient` per test) and `apiError(status, code)`.
- Fake the service method (`vi.spyOn(authService, "login")`), never the hook or the component under test. A call nobody faked
  fails instead of reaching the network. This is for tests only: no mocks or fake data elsewhere in `src/`.
- Find elements as a user does (label, role, text), not by class or test id.
- **A mutation that sends a password, key or code has `gcTime: 0`** and a test that the mutation cache is empty after the
  page is left (`use-auth.test.tsx`).
- jsdom stays on 29.x: later versions need a newer Node than `engines` in `package.json`.

## Checks

```bash
cd frontend
pnpm install
pnpm dev          # Vite on :5173, proxies /api and /hubs to VITE_API_PROXY_TARGET (default http://localhost:5000)
pnpm lint && pnpm typecheck && pnpm test && pnpm build
pnpm exec prettier --check "src/**/*.{ts,tsx,css}"
```

`pnpm-workspace.yaml` sets `minimumReleaseAge: 1440` (versions must be at least 24 hours old). Do not add
`minimumReleaseAgeExclude` entries to get around it; pick an older version instead.
