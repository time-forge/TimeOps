import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { ApplySecretRequest, CreateSecretRequest, UpdateSecretRequest } from "@/@types/models"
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
      queryClient.invalidateQueries({ queryKey: ["UseGetAppById"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetAppRunList"] }),
    ])
}

export const useCreateSecret = (workspaceId?: string) => {
  const invalidate = useInvalidateSecrets()
  return useMutation({
    mutationFn: (request: CreateSecretRequest) => secretService.create(workspaceId!, request),
    onSuccess: invalidate,
    meta: { skipErrorToast: true },
  })
}

export const useUpdateSecret = (workspaceId?: string) => {
  const invalidate = useInvalidateSecrets()
  return useMutation({
    mutationFn: ({ secretId, request }: { secretId: string; request: UpdateSecretRequest }) =>
      secretService.update(workspaceId!, secretId, request),
    onSuccess: invalidate,
    meta: { skipErrorToast: true },
  })
}

export const useDeleteSecret = (workspaceId?: string) => {
  const invalidate = useInvalidateSecrets()
  return useMutation({
    mutationFn: (secretId: string) => secretService.remove(workspaceId!, secretId),
    onSuccess: invalidate,
  })
}

export const useApplySecret = (workspaceId?: string) => {
  const invalidate = useInvalidateSecrets()
  return useMutation({
    mutationFn: ({ secretId, request }: { secretId: string; request: ApplySecretRequest }) =>
      secretService.apply(workspaceId!, secretId, request),
    onSuccess: invalidate,
  })
}
