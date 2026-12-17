import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { ActionOptions } from "@/lib/action"
import { twoFactorService } from "@/services/api/two-factor-service"

export const TWO_FACTOR_QUERY_KEYS = {
  UseGetTwoFactor: () => ["UseGetTwoFactor"],
}

export const useGetTwoFactor = () =>
  useQuery({
    queryKey: TWO_FACTOR_QUERY_KEYS.UseGetTwoFactor(),
    queryFn: twoFactorService.getStatus,
  })

function useRefreshStatus() {
  const queryClient = useQueryClient()
  return () => queryClient.invalidateQueries({ queryKey: TWO_FACTOR_QUERY_KEYS.UseGetTwoFactor() })
}

/** A new key; the status also changes when a recovery code was used for it. */
export const useBeginTwoFactorSetup = (options?: ActionOptions) =>
  useMutation({
    mutationFn: twoFactorService.beginSetup,
    onSuccess: useRefreshStatus(),
    // Passwords, keys and codes must not stay in the cache after the page is left (all mutations here).
    gcTime: 0,
    meta: options?.meta,
  })

export const useEnableTwoFactor = (options?: ActionOptions) =>
  useMutation({
    mutationFn: twoFactorService.enable,
    onSuccess: useRefreshStatus(),
    gcTime: 0,
    meta: options?.meta,
  })

export const useReplaceRecoveryCodes = (options?: ActionOptions) =>
  useMutation({
    mutationFn: twoFactorService.replaceRecoveryCodes,
    onSuccess: useRefreshStatus(),
    gcTime: 0,
    meta: options?.meta,
  })

export const useDisableTwoFactor = (options?: ActionOptions) =>
  useMutation({
    mutationFn: twoFactorService.disable,
    onSuccess: useRefreshStatus(),
    gcTime: 0,
    meta: options?.meta,
  })
