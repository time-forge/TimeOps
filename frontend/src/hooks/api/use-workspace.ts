import { useMutation, useQueryClient } from "@tanstack/react-query"

import { WORKSPACE_LIST_QUERY_KEY } from "@/hooks/use-workspace-id"
import type { ActionOptions } from "@/lib/action"
import type { UpdateWorkspaceRequest } from "@/@types/models"
import { workspaceService } from "@/services/api/workspace-service"

export const useCreateWorkspace = (options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: workspaceService.create,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: WORKSPACE_LIST_QUERY_KEY }),
    meta: options?.meta,
  })
}

export const useUpdateWorkspace = (workspaceId: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (request: UpdateWorkspaceRequest) => workspaceService.update(workspaceId, request),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: WORKSPACE_LIST_QUERY_KEY }),
    meta: options?.meta,
  })
}

/** The page loads another address afterwards: nothing to invalidate. */
export const useDeleteWorkspace = (workspaceId: string, options?: ActionOptions) =>
  useMutation({ mutationFn: () => workspaceService.remove(workspaceId), meta: options?.meta })
