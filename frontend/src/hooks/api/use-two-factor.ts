import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { ActionOptions } from "@/lib/action"
import { AUTH_QUERY_KEYS } from "@/hooks/api/use-auth"
import type { CurrentUser } from "@/services/api/auth-service"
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

export const useEnableTwoFactor = (options?: ActionOptions) => {
  const queryClient = useQueryClient()
  const refreshStatus = useRefreshStatus()
  return useMutation({
    mutationFn: twoFactorService.enable,
    onSuccess: () => {
      // The app's guard reads it from the cache: a required setup is done now.
      queryClient.setQueryData<CurrentUser>(
        AUTH_QUERY_KEYS.UseGetMe(),
        (me) => me && { ...me, twoFactorSetupRequired: false }
      )
      return refreshStatus()
    },
    gcTime: 0,
    meta: options?.meta,
  })
}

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
