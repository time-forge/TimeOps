import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { RuntimeMode, UpdateNavigationSettingsRequest } from "@/@types/models"
import type { ActionOptions } from "@/lib/action"
import { DEFAULT_RUNTIME_MODE } from "@/lib/runtime-mode"
import { OVERVIEW_QUERY_KEYS } from "@/hooks/api/use-overview"
import { workspaceService } from "@/services/api/workspace-service"

export const NAVIGATION_SETTINGS_QUERY_KEYS = {
  UseGetNavigationSettings: (workspaceId?: string) => ["UseGetNavigationSettings", workspaceId],
}

export const useGetNavigationSettings = (workspaceId?: string) =>
  useQuery({
    queryKey: NAVIGATION_SETTINGS_QUERY_KEYS.UseGetNavigationSettings(workspaceId),
    queryFn: () => workspaceService.getNavigation(workspaceId!),
    enabled: Boolean(workspaceId),
    staleTime: Infinity,
  })

/** The workspace's runtime mode; the default (`docker`) while loading or when the call fails. */
export function useRuntimeMode(workspaceId?: string): RuntimeMode {
  return useGetNavigationSettings(workspaceId).data?.runtimeMode ?? DEFAULT_RUNTIME_MODE
}

/** A save based on an older read answers 409 CONCURRENCY_CONFLICT: the settings are reloaded either way. */
export const useUpdateNavigationSettings = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  const key = NAVIGATION_SETTINGS_QUERY_KEYS.UseGetNavigationSettings(workspaceId)
  return useMutation({
    mutationFn: (request: UpdateNavigationSettingsRequest) =>
      workspaceService.updateNavigation(workspaceId!, request),
    onSuccess: (saved) => {
      queryClient.setQueryData(key, saved)
      // The overview leaves out what the mode hides.
      void queryClient.invalidateQueries({
        queryKey: OVERVIEW_QUERY_KEYS.UseGetOverview(workspaceId),
      })
    },
    onError: () => queryClient.invalidateQueries({ queryKey: key }),
    meta: options?.meta,
  })
}
