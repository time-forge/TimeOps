import { useQuery } from "@tanstack/react-query"

import { serverService } from "@/services/api/server-service"

export const SERVER_QUERY_KEYS = {
  UseGetServerList: () => ["UseGetServerList"],
}

export const useGetServerList = () =>
  useQuery({
    queryKey: SERVER_QUERY_KEYS.UseGetServerList(),
    queryFn: serverService.getList,
  })
