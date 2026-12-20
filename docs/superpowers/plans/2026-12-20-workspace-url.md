# Workspace in the URL (plan, 2026-12-20)

Spec: `docs/superpowers/specs/2026-12-20-workspace-url-design.md`. Frontend only; the backend does not change.

## Task 1: read the prefix

- Create `frontend/src/lib/workspace-url.ts`: `workspaceSlugFromPath(pathname)` (pattern of the Api's slug, prefix
  `/w/{slug}` followed by `/` or the end), `workspaceBasepath(slug)`, and the values of this page load
  `WORKSPACE_SLUG` / `WORKSPACE_BASEPATH` read once from `window.location.pathname`.
- Test first (`workspace-url.test.ts`): `/w/team-a`, `/w/team-a/`, `/w/team-a/servers/x` → `team-a`; `/servers`,
  `/w/`, `/w`, `/w/Team`, `/w/1a`, `/w/a-`, `/w/../x`, `/w/a%2Fb`, `/wx/a`, `/x/w/a` → none.

## Task 2: router basepath

- `frontend/src/router.tsx`: `basepath: WORKSPACE_BASEPATH`.
- Test (`router-basepath.test.tsx`, memory history at `/w/team-a/servers`): the route sees `/servers`; a
  `Link to="/runs"` renders `/w/team-a/runs`; `navigate({ href: "/runs" })` (what login does with `redirect`) lands on
  `/w/team-a/runs`.

## Task 3: the selected workspace

- `frontend/src/hooks/use-workspace-id.ts`: pure `selectWorkspace(list, slug)`: slug given → the entry with that slug or
  undefined (never the default); no slug → `default`, else the first. `useWorkspace` uses it with `WORKSPACE_SLUG`.
  `useWorkspaceId` / `useWorkspaceRole` keep their signatures (62 callers unchanged). Add `useWorkspaceMissing()`:
  true once the list is loaded and the prefix names no entry.
- Test first (`use-workspace-id.test.ts`).

## Task 4: unknown slug

- `frontend/src/routes/_app.tsx`: `AppLayout` renders a "Workspace not found" card instead of the page while
  `useWorkspaceMissing()`; its link is a plain `<a href="/">` (outside the `basepath`).

## Task 5: docs and checks

- `docs/ui.md` "Routes": the `/w/{slug}` prefix.
- `pnpm lint && pnpm typecheck && pnpm test && pnpm build`, prettier; open `/w/<slug>/servers` and `/w/typo` in the
  running app.

## Step 2 (spec "Step 2: switcher and Create workspace")

### Task 6: address of a workspace

- `lib/workspace-url.ts`: `isWorkspaceSlug(value)` (the Api's pattern, 63 at most; `workspaceSlugFromPath` uses it) and
  `workspaceHomeHref(slug)` → `/w/{slug}/`, or `/` for anything that is not a slug.
- Tests first; a property in `hostile-input.fuzz.test.ts`: the result is always a same-origin path.

### Task 7: create call

- `services/api/workspace-service.ts` `create`; `hooks/api/use-workspace.ts` `useCreateWorkspace(options?)` invalidates the
  workspace list.

### Task 8: dialog

- `components/workspaces/create-workspace-dialog.tsx` (pattern of `CreateRoleDialog`): name, slug, description; zod mirrors
  the Api (`CreateWorkspaceValidator`); `WORKSPACE_SLUG_TAKEN` → slug field; `onCreated(workspace)`.
- Tests: sends trimmed values (empty slug → null), refuses a bad slug before calling, shows a taken slug on its field.

### Task 9: switcher

- `components/layout/workspace-switcher.tsx` in `AppSidebar`'s new `SidebarHeader`; switching and creating call
  `window.location.assign(workspaceHomeHref(slug))`.
- Tests: lists the workspaces with the current one checked; picking another goes to `/w/{slug}/`; "Create workspace" only
  for a system admin.

### Task 10: docs and checks

- `docs/ui.md` "Layout"; `docs/user-guide/workspaces.md` (+ README index); the frontend checks.

## Step 3 (spec "Step 3: rename and delete")

### Task 11: Api rules for the default workspace

- Tests first (`WorkspaceTests`, own database per test, a second workspace so `WORKSPACE_LAST` does not answer first):
  delete the default → 409 `WORKSPACE_DEFAULT` and it still exists; change its slug → 409 `WORKSPACE_DEFAULT_SLUG`;
  change its name and description with the same slug → 200.
- `WorkspaceErrors`: codes `WORKSPACE_DEFAULT`, `WORKSPACE_DEFAULT_SLUG`; `WorkspaceService.DeleteAsync` /
  `UpdateAsync` check `Workspace.DefaultSlug`; `IWorkspaceService` comments. New `docs/api/workspaces.md`.
- Backend suite on SQLite and Postgres (no schema change, but delete runs cascades on both).

### Task 12: frontend calls

- `workspace-service` `update`, `remove`; `use-workspace.ts` `useUpdateWorkspace`, `useDeleteWorkspace`;
  `DEFAULT_WORKSPACE_SLUG` exported from `use-workspace-id.ts`.

### Task 13: Settings → General cards

- `components/settings/workspace-card.tsx` (form; slug read-only for the default; warning when the slug changes; after
  saving a new slug under `/w/{old}` loads `/w/{new}/settings`) and `workspace-delete-card.tsx` (system admins, not the
  default; `ConfirmDialog` with the name; then loads `/`).
- Tests: save sends the values; slug of the default read-only; slug change warns and reloads at the new address; delete
  card hidden for the default and for non system admins; delete after typing the name, then `/`.

### Task 14: docs and checks

- `docs/ui.md` `/settings` row, `docs/user-guide/workspaces.md`; frontend checks.
