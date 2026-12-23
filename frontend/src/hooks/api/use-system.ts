import { useQuery } from "@tanstack/react-query"

import { systemService } from "@/services/api/system-service"

export const SYSTEM_QUERY_KEYS = {
  UseGetSystemInfo: () => ["UseGetSystemInfo"],
}

/**
 * The running TimeOps (its version): fixed while the process runs, so read once per page load. After an upgrade a
 * reload shows the new one (the Api answers `no-store`, so the browser keeps no copy).
 */
export const useGetSystemInfo = () =>
  useQuery({
    queryKey: SYSTEM_QUERY_KEYS.UseGetSystemInfo(),
    queryFn: systemService.getInfo,
    staleTime: Infinity,
  })
