import { useQuery } from "@tanstack/react-query"

import { workspaceService } from "@/services/api/workspace-service"

const DEFAULT_WORKSPACE_SLUG = "default"

/** The workspace list (shared by every page that needs it). */
export const WORKSPACE_LIST_QUERY_KEY = ["UseGetWorkspaceList"]

/** The fixed role of a workspace's admins (TimeOps.Domains WorkspaceRoles.Admin); system admins have it everywhere. */
const WORKSPACE_ADMIN_ROLE = "admin"

/**
 * The workspace the pages work in. TODO: workspace switcher; until then the "default" workspace (created on the
 * Api's first start), or the first one when it was renamed. Undefined while loading.
 */
function useWorkspace() {
  const { data } = useQuery({
    queryKey: WORKSPACE_LIST_QUERY_KEY,
    queryFn: workspaceService.getList,
    staleTime: Infinity,
  })
  return data?.find((w) => w.slug === DEFAULT_WORKSPACE_SLUG) ?? data?.[0]
}

export const useWorkspaceId = (): string | undefined => useWorkspace()?.id

/** Whether the signed-in user is an admin of the workspace. Only shows or hides actions: the Api checks itself. */
export const useIsWorkspaceAdmin = () => useWorkspace()?.role === WORKSPACE_ADMIN_ROLE
