import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { CreateApiTokenRequest } from "@/@types/models"
import type { ActionOptions } from "@/lib/action"
import { apiTokenService } from "@/services/api/api-token-service"

export const API_TOKEN_QUERY_KEYS = {
  UseGetMyApiTokens: ["UseGetMyApiTokens"],
  UseGetAllApiTokens: ["UseGetAllApiTokens"],
}

export const useGetMyApiTokens = () =>
  useQuery({ queryKey: API_TOKEN_QUERY_KEYS.UseGetMyApiTokens, queryFn: apiTokenService.listMine })

/** Every user's tokens: system admins only (`enabled`); the Api refuses others anyway. */
export const useGetAllApiTokens = (enabled: boolean) =>
  useQuery({
    queryKey: API_TOKEN_QUERY_KEYS.UseGetAllApiTokens,
    queryFn: apiTokenService.listAll,
    enabled,
  })

const useInvalidateApiTokens = () => {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: API_TOKEN_QUERY_KEYS.UseGetMyApiTokens }),
      queryClient.invalidateQueries({ queryKey: API_TOKEN_QUERY_KEYS.UseGetAllApiTokens }),
    ])
}

export const useCreateApiToken = (options?: ActionOptions) => {
  const invalidate = useInvalidateApiTokens()
  return useMutation({
    mutationFn: (request: CreateApiTokenRequest) => apiTokenService.create(request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

/** `any`: a system admin revoking another user's token (admin route). */
export const useRevokeApiToken = (options?: ActionOptions) => {
  const invalidate = useInvalidateApiTokens()
  return useMutation({
    mutationFn: ({ tokenId, any }: { tokenId: string; any: boolean }) =>
      any ? apiTokenService.revokeAny(tokenId) : apiTokenService.revokeMine(tokenId),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}
