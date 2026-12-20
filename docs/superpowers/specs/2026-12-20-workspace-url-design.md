# Workspace in the URL (design, 2026-12-20)

The UI works in one workspace at a time. Until now it always picked the `default` workspace (or the first one when that
was renamed), and the address never said which one. This step puts the workspace in the address, so a link opens the
same workspace for everyone and two tabs can work in two workspaces. The switcher and "Create workspace" in the sidebar
come next, on top of this.

## Decisions

- **The workspace is a path prefix: `/w/{slug}/…`** (`/w/team-a/servers`), and **the address always carries it**
  (decided 2026-12-20, after step 3): a signed-in page without it (`/servers?x=1`) loads `/w/default/servers?x=1` at once
  (`replace`, so Back does not return to it), or the first workspace the user has when there is no `default`. Old links
  and bookmarks keep working through that redirect. `/login`, `/setup` and `/two-factor-setup` are not redirected.
- **Slug, not id**: readable and short. A slug change breaks old links; the rename form says so (with the switcher step).
- **No cookie, no `localStorage`.** The Api already takes the workspace id in its own routes
  (`/api/v1/workspaces/{id}/…`); a remembered choice would let a shared link open another workspace than its sender's,
  and a second tab change under the first one's feet. An address without a prefix always means the default workspace.
- **The router's `basepath`** carries the prefix: the slug is read once from `window.location` when the page loads
  (`lib/workspace-url.ts`) and set as `basepath` (`router.tsx`). Every `<Link to="/servers">`, `navigate` and
  `useLocation().pathname` stays as it is; the router adds and strips the prefix. Switching workspace loads the page
  again (`window.location.assign`), which also drops every cached query and store of the old workspace.
- **An unknown slug never falls back to the default workspace**: `/w/typo/servers` shows "Workspace not found" with a
  link to the default workspace, so nobody acts on `default` while the address names another one. The Api answers 404
  for a workspace the user is not a member of, so "not found" and "not yours" look the same in the UI too.
- **Backend: no change.** The Api's routes take the workspace id; the UI's fallback already answers `index.html` for
  any path outside `/api`, `/hubs`, `/openapi`, `/mcp` and the health checks.

## Behaviour

| Address | Workspace |
|---|---|
| `/servers` | redirected to `/w/default/servers` (or the first workspace the user has when `default` was renamed or is not theirs) |
| `/w/team-a/servers` | `team-a` |
| `/w/typo/servers` | none: "Workspace not found", link to `/` |
| `/w/Team-A/…`, `/w/1abc/…` | not a slug (the Api's pattern `^[a-z](?:[a-z0-9-]*[a-z0-9])?$`): no prefix, so the router's own "not found" page |

Sign-in, two-factor setup and the 401 redirect keep the prefix: `/login`, `/two-factor-setup` render under the same
`basepath`, and their `redirect` is the router's internal address, which the router writes back with the prefix.

## Security

- The slug only selects an entry of the list the Api returned for the signed-in user (`GET /workspaces`); it never
  reaches a request. Requests carry the id of that entry, and the Api checks membership on every one.
- The prefix is read with a strict pattern (lowercase letter first, then letters, digits, hyphens); anything else is not a
  prefix. `safeRedirect` is unchanged and still sees router-internal addresses only.

## Step 2: switcher and "Create workspace"

- **Switcher at the top of the sidebar** (`SidebarHeader`, the same in the global, cluster and Docker host menus): the
  current workspace's name and the user's role in it; the menu lists every workspace the user has (`GET /workspaces`,
  name + slug), a check on the current one. Picking another loads `/w/{slug}/` (its Overview): the open page's object
  (a server, an app) does not exist in the other workspace.
- **Create workspace** at the end of the menu, **system admins only** (the Api's `POST /workspaces` requires it; an
  installation-wide action, so the UI may check `isSystemAdmin` like the Users page). A dialog: name (required, at most
  200), slug (optional: the Api makes one from the name, accents removed; typed, it follows the Api's pattern), description
  (optional, at most 1000). The slug is shown as the address `/w/{slug}`. On success the page loads the new workspace.
  `WORKSPACE_SLUG_TAKEN` is shown on the slug field.
- **A new workspace is empty**: servers, clusters, Docker hosts, credentials, secrets and environments are not shared.
  System admins see every workspace; other people only after a system admin gives them a role in it (Users page).
- The address is built only from a slug that passes the Api's pattern (`workspaceHomeHref`); anything else goes to `/`.

## Step 3: rename and delete

- **The default workspace is the one with slug `default`** (`Workspace.DefaultSlug`, created on the first start): the one an
  address without `/w/…` opens. The Api **refuses to delete it** (409 `WORKSPACE_DEFAULT`) and **refuses to change its
  slug** (409 `WORKSPACE_DEFAULT_SLUG`): with another slug it would lose its protection and `/servers` would open another
  workspace. Its name and description can change. An older installation whose default slug was already changed has no
  default workspace: only the "last workspace" rule (409 `WORKSPACE_LAST`) protects it; giving a workspace the slug
  `default` makes it the default one.
- **Settings → General, card "Workspace"**: name, slug, description, Save (`PUT /workspaces/{id}`, permission
  `workspace.edit`; the UI shows it to everyone, the Api refuses others). The slug field is read-only for the default
  workspace, with the reason. Changing the slug warns that links and bookmarks with `/w/{old}` stop working; after saving,
  a page under `/w/{old}` loads `/w/{new}/settings`.
- **Card "Delete workspace"**, system admins only (the Api requires it), not shown for the default workspace (a note
  instead). Type-to-confirm with the workspace's name. The text says what goes: everything TimeOps keeps for the
  workspace (servers, Docker hosts, clusters, applications, runs, credentials, secrets, variables, environments, domains);
  and what stays: containers, releases and files on the servers and clusters keep running, unmanaged. Then the page loads
  `/` (the default workspace).
- Deleting removes the rows by cascade, as before (`WorkspaceDeleteTests`); no "must be empty" rule.

## Step 4: audit

- Create and rename are recorded in the workspace's own trail (category `workspace`, `workspace.create` /
  `workspace.update` with the changed fields and the previous name and slug; the description is only named); delete is
  recorded at installation level (`workspace.delete`, no workspace), like users and roles. No page lists
  installation-level events yet: they are in the `audit_events` table.

## Out of scope

- Uninstalling what a workspace runs before deleting it; moving resources between workspaces.
