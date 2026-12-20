/**
 * The workspace a page works in is a path prefix: `/w/{slug}/servers` (docs/superpowers/specs/2026-12-20-workspace-url-design.md).
 * Without it the page works in the default workspace. The slug only picks an entry of the user's workspace list; requests
 * carry that entry's id.
 */

/** The Api's slug rule (`Workspace.SlugPattern`, at most `Workspace.SlugMaxLength` = 63 characters). */
const SLUG = "[a-z](?:[a-z0-9-]{0,61}[a-z0-9])?"
const SLUG_ONLY = new RegExp(`^${SLUG}$`)
const PREFIX = new RegExp(`^/w/(${SLUG})(?:/|$)`)

export const isWorkspaceSlug = (value: string) => SLUG_ONLY.test(value)

export function workspaceSlugFromPath(pathname: string): string | undefined {
  return PREFIX.exec(pathname)?.[1]
}

export const workspaceBasepath = (slug: string | undefined) => (slug ? `/w/${slug}` : "/")

/** Where switching to a workspace goes: its Overview. Built only from a slug; anything else is the root. */
export const workspaceHomeHref = (slug: string) => (isWorkspaceSlug(slug) ? `/w/${slug}/` : "/")

/**
 * A page's router address (`/servers?x=1`) inside a workspace: `/w/{slug}/servers?x=1`. Undefined for a slug that is not
 * one or an address that is not a path of this origin.
 */
export function withWorkspace(slug: string, href: string): string | undefined {
  if (!isWorkspaceSlug(slug) || !href.startsWith("/") || href.startsWith("//")) return undefined
  return `/w/${slug}${href}`
}

/** Loading the page again drops every query and store of the old workspace. */
export const loadPage = (href: string) => window.location.assign(href)

/** The slug of this page load: read once, because switching workspace loads the page again. */
export const WORKSPACE_SLUG = workspaceSlugFromPath(window.location.pathname)

/** The router's basepath (router.tsx): links and pages never see the prefix. */
export const WORKSPACE_BASEPATH = workspaceBasepath(WORKSPACE_SLUG)
