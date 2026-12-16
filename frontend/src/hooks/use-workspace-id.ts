import { useQuery } from "@tanstack/react-query"

import { workspaceService } from "@/services/api/workspace-service"

const DEFAULT_WORKSPACE_SLUG = "default"

/** The workspace list (shared by every page that needs it). */
export const WORKSPACE_LIST_QUERY_KEY = ["UseGetWorkspaceList"]

export const useGetWorkspaceList = () =>
  useQuery({
    queryKey: WORKSPACE_LIST_QUERY_KEY,
    queryFn: workspaceService.getList,
    staleTime: Infinity,
  })

/**
 * The workspace the pages work in. TODO: workspace switcher; until then the "default" workspace (created on the
 * Api's first start), or the first one when it was renamed. Undefined while loading.
 */
function useWorkspace() {
  const { data } = useGetWorkspaceList()
  return data?.find((w) => w.slug === DEFAULT_WORKSPACE_SLUG) ?? data?.[0]
}

export const useWorkspaceId = (): string | undefined => useWorkspace()?.id

/** The signed-in user's role in the workspace; null or undefined without one. */
export const useWorkspaceRole = () => useWorkspace()?.role
