import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import { authService, type CurrentUser } from "@/services/api/auth-service"
import type { ActionOptions } from "@/lib/action"
import { SYSTEM_ADMIN_ROLE } from "@/lib/api-token"

export const AUTH_QUERY_KEYS = {
  UseGetSetupStatus: () => ["UseGetSetupStatus"],
  UseGetMe: () => ["UseGetMe"],
}

// A 401 is an answer ("not signed in"), not a transient failure: never retry auth queries.
export const setupStatusQuery = {
  queryKey: AUTH_QUERY_KEYS.UseGetSetupStatus(),
  queryFn: authService.getSetupStatus,
  retry: false,
} as const

export const meQuery = {
  queryKey: AUTH_QUERY_KEYS.UseGetMe(),
  queryFn: authService.getMe,
  retry: false,
  staleTime: 5 * 60_000,
} as const

export const useGetMe = () => useQuery(meQuery)

export const isSystemAdmin = (user: CurrentUser | undefined) =>
  user?.roles.includes(SYSTEM_ADMIN_ROLE) ?? false

/** Stores the signed-in user so the guarded layout does not refetch it. */
function useSignedIn() {
  const queryClient = useQueryClient()
  return (user: CurrentUser) => {
    queryClient.setQueryData(AUTH_QUERY_KEYS.UseGetSetupStatus(), { needsSetup: false })
    queryClient.setQueryData(AUTH_QUERY_KEYS.UseGetMe(), user)
  }
}

// Login and setup pages show their own error box, so the global error toast is skipped.
export const useLogin = (options?: ActionOptions) => {
  const onSignedIn = useSignedIn()
  return useMutation({
    mutationFn: authService.login,
    onSuccess: onSignedIn,
    // Passwords must not stay in the mutation cache after the page is left (also in the two hooks below).
    gcTime: 0,
    meta: options?.meta,
  })
}

export const useCompleteSetup = (options?: ActionOptions) => {
  const onSignedIn = useSignedIn()
  return useMutation({
    mutationFn: authService.completeSetup,
    onSuccess: onSignedIn,
    gcTime: 0,
    meta: options?.meta,
  })
}

export const useChangePassword = (options?: ActionOptions) => {
  const onSignedIn = useSignedIn()
  return useMutation({
    mutationFn: authService.changePassword,
    onSuccess: onSignedIn,
    gcTime: 0,
    meta: options?.meta,
  })
}

export const useLogout = (options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    meta: options?.meta,
    mutationFn: authService.logout,
    onSuccess: () => queryClient.clear(),
  })
}
