import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { CreateCredentialRequest, UpdateCredentialRequest } from "@/@types/models"
import { SERVER_QUERY_KEYS } from "@/hooks/api/use-server"
import { SOURCE_REPOSITORY_QUERY_KEYS } from "@/hooks/api/use-source-repository"
import type { ActionOptions } from "@/lib/action"
import { credentialService } from "@/services/api/credential-service"

export const CREDENTIAL_QUERY_KEYS = {
  UseGetCredentialList: (workspaceId?: string) => ["UseGetCredentialList", workspaceId],
  All: ["UseGetCredentialList"],
}

export const useGetCredentialList = (workspaceId?: string) =>
  useQuery({
    queryKey: CREDENTIAL_QUERY_KEYS.UseGetCredentialList(workspaceId),
    queryFn: () => credentialService.getList(workspaceId!),
    enabled: Boolean(workspaceId),
  })

/** Servers and repositories show their credential's name, so they refresh with the library. */
const useInvalidateCredentials = (workspaceId?: string) => {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({
        queryKey: CREDENTIAL_QUERY_KEYS.UseGetCredentialList(workspaceId),
      }),
      queryClient.invalidateQueries({
        queryKey: SOURCE_REPOSITORY_QUERY_KEYS.UseGetSourceRepositoryList(workspaceId),
      }),
      queryClient.invalidateQueries({ queryKey: SERVER_QUERY_KEYS.AllDetails }),
    ])
}

export const useCreateCredential = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateCredentials(workspaceId)
  return useMutation({
    mutationFn: (request: CreateCredentialRequest) =>
      credentialService.create(workspaceId!, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useUpdateCredential = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateCredentials(workspaceId)
  return useMutation({
    mutationFn: ({
      credentialId,
      request,
    }: {
      credentialId: string
      request: UpdateCredentialRequest
    }) => credentialService.update(workspaceId!, credentialId, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useDeleteCredential = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateCredentials(workspaceId)
  return useMutation({
    mutationFn: (credentialId: string) => credentialService.remove(workspaceId!, credentialId),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}
