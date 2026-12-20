import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type {
  ApplyVariableRequest,
  CreateVariableRequest,
  UpdateVariableRequest,
} from "@/@types/models"
import type { ActionOptions } from "@/lib/action"
import { variableService } from "@/services/api/variable-service"

export const VARIABLE_QUERY_KEYS = {
  UseGetVariableList: (workspaceId?: string) => ["UseGetVariableList", workspaceId],
}

export const useGetVariableList = (workspaceId?: string) =>
  useQuery({
    queryKey: VARIABLE_QUERY_KEYS.UseGetVariableList(workspaceId),
    queryFn: () => variableService.getList(workspaceId!),
    enabled: Boolean(workspaceId),
  })

/** A variable change moves "variables changed" on applications and the version their runs used. */
const useInvalidateVariables = () => {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ["UseGetVariableList"] }),
      // Variable counts of the groups.
      queryClient.invalidateQueries({ queryKey: ["UseGetVariableGroupList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetAppById"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetAppRunList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetDockerAppById"] }),
    ])
}

export const useCreateVariable = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateVariables()
  return useMutation({
    mutationFn: (request: CreateVariableRequest) => variableService.create(workspaceId!, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useUpdateVariable = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateVariables()
  return useMutation({
    mutationFn: ({ variableId, request }: { variableId: string; request: UpdateVariableRequest }) =>
      variableService.update(workspaceId!, variableId, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useDeleteVariable = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateVariables()
  return useMutation({
    meta: options?.meta,
    mutationFn: (variableId: string) => variableService.remove(workspaceId!, variableId),
    onSuccess: invalidate,
  })
}

export const useApplyVariable = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateVariables()
  return useMutation({
    meta: options?.meta,
    mutationFn: ({ variableId, request }: { variableId: string; request: ApplyVariableRequest }) =>
      variableService.apply(workspaceId!, variableId, request),
    onSuccess: invalidate,
  })
}
