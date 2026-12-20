import { useQuery } from "@tanstack/react-query"

import type { Workspace } from "@/@types/models"
import { WORKSPACE_SLUG } from "@/lib/workspace-url"
import { workspaceService } from "@/services/api/workspace-service"

/** The Api's `Workspace.DefaultSlug`: an address without a workspace opens it; never deleted, its slug never changes. */
export const DEFAULT_WORKSPACE_SLUG = "default"

/** The workspace list (shared by every page that needs it). */
export const WORKSPACE_LIST_QUERY_KEY = ["UseGetWorkspaceList"]

export const workspaceListQuery = {
  queryKey: WORKSPACE_LIST_QUERY_KEY,
  // Called through the service object, so a test's spy on it is reached.
  queryFn: () => workspaceService.getList(),
  staleTime: Infinity,
}

export const useGetWorkspaceList = () => useQuery(workspaceListQuery)

/**
 * The workspace of the address (`/w/{slug}`, lib/workspace-url.ts): the one with that slug, never another one when it is
 * unknown. Without a slug the "default" workspace (created on the Api's first start), or the first one when it was
 * renamed. Undefined while loading.
 */
export function selectWorkspace(
  list: Workspace[] | undefined,
  slug: string | undefined
): Workspace | undefined {
  if (slug) return list?.find((w) => w.slug === slug)
  return list?.find((w) => w.slug === DEFAULT_WORKSPACE_SLUG) ?? list?.[0]
}

/** The workspace the pages work in; undefined while loading or when the address names an unknown one. */
export function useCurrentWorkspace() {
  const { data } = useGetWorkspaceList()
  return selectWorkspace(data, WORKSPACE_SLUG)
}

/** The address names a workspace the user does not have (or that does not exist): known once the list is loaded. */
export function useWorkspaceMissing(slug: string | undefined = WORKSPACE_SLUG): boolean {
  const { data } = useGetWorkspaceList()
  return data !== undefined && selectWorkspace(data, slug) === undefined
}

export const useWorkspaceId = (): string | undefined => useCurrentWorkspace()?.id

/** The signed-in user's role in the workspace; null or undefined without one. */
export const useWorkspaceRole = () => useCurrentWorkspace()?.role
