import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { CreateVariableGroupRequest, UpdateVariableGroupRequest } from "@/@types/models"
import type { ActionOptions } from "@/lib/action"
import { variableGroupService } from "@/services/api/variable-group-service"

export const VARIABLE_GROUP_QUERY_KEYS = {
  UseGetVariableGroupList: (workspaceId?: string) => ["UseGetVariableGroupList", workspaceId],
}

export const useGetVariableGroupList = (workspaceId?: string) =>
  useQuery({
    queryKey: VARIABLE_GROUP_QUERY_KEYS.UseGetVariableGroupList(workspaceId),
    queryFn: () => variableGroupService.getList(workspaceId!),
    enabled: Boolean(workspaceId),
  })

/** Groups name secrets and applications: their lists show group names and counts. */
const useInvalidateGroups = () => {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ["UseGetVariableGroupList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetSecretList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetVariableList"] }),
    ])
}

export const useCreateVariableGroup = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateGroups()
  return useMutation({
    mutationFn: (request: CreateVariableGroupRequest) =>
      variableGroupService.create(workspaceId!, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useUpdateVariableGroup = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateGroups()
  return useMutation({
    mutationFn: ({ groupId, request }: { groupId: string; request: UpdateVariableGroupRequest }) =>
      variableGroupService.update(workspaceId!, groupId, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useDeleteVariableGroup = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateGroups()
  return useMutation({
    mutationFn: (groupId: string) => variableGroupService.remove(workspaceId!, groupId),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}
