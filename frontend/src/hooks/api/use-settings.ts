import { useQuery } from "@tanstack/react-query"

import { settingsService } from "@/services/api/settings-service"

/** Used when the settings call fails (docs/api/servers.md). */
export const DEFAULT_METRICS_REFRESH_SECONDS = 30

export const useGetUiSettings = () =>
  useQuery({ queryKey: ["UseGetUiSettings"], queryFn: settingsService.getUi, staleTime: Infinity })

/** Polling interval of server metrics, in milliseconds. */
export function useMetricsRefreshMs(): number {
  const { data } = useGetUiSettings()
  return (data?.serverMetricsRefreshSeconds ?? DEFAULT_METRICS_REFRESH_SECONDS) * 1000
}
