import { useQuery } from "@tanstack/react-query"

import { runService } from "@/services/api/run-service"

export const RUN_QUERY_KEYS = {
  UseGetRunList: () => ["UseGetRunList"],
}

export const useGetRunList = () =>
  useQuery({
    queryKey: RUN_QUERY_KEYS.UseGetRunList(),
    queryFn: runService.getList,
  })
