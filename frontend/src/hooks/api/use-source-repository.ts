import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type {
  CreateSourceRepositoryRequest,
  TestSourceConnectionRequest,
  UpdateSourceRepositoryRequest,
} from "@/@types/models"
import { CREDENTIAL_QUERY_KEYS } from "@/hooks/api/use-credential"
import type { ActionOptions } from "@/lib/action"
import { sourceRepositoryService } from "@/services/api/source-repository-service"

export const SOURCE_REPOSITORY_QUERY_KEYS = {
  UseGetSourceRepositoryList: (workspaceId?: string) => ["UseGetSourceRepositoryList", workspaceId],
}

export const useGetSourceRepositoryList = (workspaceId?: string) =>
  useQuery({
    queryKey: SOURCE_REPOSITORY_QUERY_KEYS.UseGetSourceRepositoryList(workspaceId),
    queryFn: () => sourceRepositoryService.getList(workspaceId!),
    enabled: Boolean(workspaceId),
  })

const useInvalidateRepositories = (workspaceId?: string) => {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({
        queryKey: SOURCE_REPOSITORY_QUERY_KEYS.UseGetSourceRepositoryList(workspaceId),
      }),
      // "Used by" of the credential library changes with the repositories.
      queryClient.invalidateQueries({
        queryKey: CREDENTIAL_QUERY_KEYS.UseGetCredentialList(workspaceId),
      }),
    ])
}

export const useCreateSourceRepository = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateRepositories(workspaceId)
  return useMutation({
    mutationFn: (request: CreateSourceRepositoryRequest) =>
      sourceRepositoryService.create(workspaceId!, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useUpdateSourceRepository = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateRepositories(workspaceId)
  return useMutation({
    mutationFn: ({
      repositoryId,
      request,
    }: {
      repositoryId: string
      request: UpdateSourceRepositoryRequest
    }) => sourceRepositoryService.update(workspaceId!, repositoryId, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useDeleteSourceRepository = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateRepositories(workspaceId)
  return useMutation({
    mutationFn: (repositoryId: string) =>
      sourceRepositoryService.remove(workspaceId!, repositoryId),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

/** Tests a saved repository; the Api stores the result, so the list refreshes. */
export const useTestSourceRepository = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateRepositories(workspaceId)
  return useMutation({
    mutationFn: ({ repositoryId, revision }: { repositoryId: string; revision?: string | null }) =>
      sourceRepositoryService.test(workspaceId!, repositoryId, { revision: revision ?? null }),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

/** Tests an unsaved form; nothing is stored. */
export const useTestSourceConnection = (workspaceId?: string, options?: ActionOptions) =>
  useMutation({
    mutationFn: (request: TestSourceConnectionRequest) =>
      sourceRepositoryService.testConnection(workspaceId!, request),
    meta: options?.meta,
  })
