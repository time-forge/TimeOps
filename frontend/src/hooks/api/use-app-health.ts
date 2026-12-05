import { keepPreviousData, useQuery } from "@tanstack/react-query"

import type { AppHealthKind } from "@/@types/models"
import { appHealthService } from "@/services/api/app-health-service"

export const APP_HEALTH_QUERY_KEYS = {
  UseGetAppHealth: (workspaceId?: string, kind?: AppHealthKind, appIds?: string[]) => [
    "UseGetAppHealth",
    workspaceId,
    kind,
    appIds,
  ],
}

/** The background checks run every few minutes: re-reading more often than this only returns the same rows. */
const STALE_MS = 30_000

/** Health of the given applications (the rows of a list page); off while there are none. */
export const useGetAppHealth = (
  workspaceId: string | undefined,
  kind: AppHealthKind,
  appIds: string[]
) =>
  useQuery({
    queryKey: APP_HEALTH_QUERY_KEYS.UseGetAppHealth(workspaceId, kind, appIds),
    queryFn: () => appHealthService.getList(workspaceId!, { kind, appIds }),
    enabled: Boolean(workspaceId) && appIds.length > 0,
    placeholderData: keepPreviousData,
    staleTime: STALE_MS,
  })
