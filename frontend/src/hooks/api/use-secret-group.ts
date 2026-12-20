import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { CreateSecretGroupRequest, UpdateSecretGroupRequest } from "@/@types/models"
import type { ActionOptions } from "@/lib/action"
import { secretGroupService } from "@/services/api/secret-group-service"

export const SECRET_GROUP_QUERY_KEYS = {
  UseGetSecretGroupList: (workspaceId?: string) => ["UseGetSecretGroupList", workspaceId],
}

export const useGetSecretGroupList = (workspaceId?: string) =>
  useQuery({
    queryKey: SECRET_GROUP_QUERY_KEYS.UseGetSecretGroupList(workspaceId),
    queryFn: () => secretGroupService.getList(workspaceId!),
    enabled: Boolean(workspaceId),
  })

/** Groups name secrets and applications: their lists show group names and counts. */
const useInvalidateGroups = () => {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ["UseGetSecretGroupList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetSecretList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetVariableList"] }),
    ])
}

export const useCreateSecretGroup = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateGroups()
  return useMutation({
    mutationFn: (request: CreateSecretGroupRequest) =>
      secretGroupService.create(workspaceId!, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useUpdateSecretGroup = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateGroups()
  return useMutation({
    mutationFn: ({ groupId, request }: { groupId: string; request: UpdateSecretGroupRequest }) =>
      secretGroupService.update(workspaceId!, groupId, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useDeleteSecretGroup = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateGroups()
  return useMutation({
    mutationFn: (groupId: string) => secretGroupService.remove(workspaceId!, groupId),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}
