import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { ApplySecretRequest, CreateSecretRequest, UpdateSecretRequest } from "@/@types/models"
import type { ActionOptions } from "@/lib/action"
import { secretService } from "@/services/api/secret-service"

export const SECRET_QUERY_KEYS = {
  UseGetSecretList: (workspaceId?: string) => ["UseGetSecretList", workspaceId],
}

export const useGetSecretList = (workspaceId?: string) =>
  useQuery({
    queryKey: SECRET_QUERY_KEYS.UseGetSecretList(workspaceId),
    queryFn: () => secretService.getList(workspaceId!),
    enabled: Boolean(workspaceId),
  })

/** A secret change moves "secrets changed" on applications and the version their runs used. */
const useInvalidateSecrets = () => {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ["UseGetSecretList"] }),
      // Secret counts and "attached to" of the groups.
      queryClient.invalidateQueries({ queryKey: ["UseGetVariableGroupList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetAppById"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetAppRunList"] }),
    ])
}

export const useCreateSecret = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateSecrets()
  return useMutation({
    mutationFn: (request: CreateSecretRequest) => secretService.create(workspaceId!, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useUpdateSecret = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateSecrets()
  return useMutation({
    mutationFn: ({ secretId, request }: { secretId: string; request: UpdateSecretRequest }) =>
      secretService.update(workspaceId!, secretId, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useDeleteSecret = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateSecrets()
  return useMutation({
    meta: options?.meta,
    mutationFn: (secretId: string) => secretService.remove(workspaceId!, secretId),
    onSuccess: invalidate,
  })
}

export const useApplySecret = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateSecrets()
  return useMutation({
    meta: options?.meta,
    mutationFn: ({ secretId, request }: { secretId: string; request: ApplySecretRequest }) =>
      secretService.apply(workspaceId!, secretId, request),
    onSuccess: invalidate,
  })
}
