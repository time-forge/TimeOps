import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { ActionOptions } from "@/lib/action"
import { rolePermissionService } from "@/services/api/role-permission-service"

export const ROLE_PERMISSION_QUERY_KEYS = {
  UseGetRolePermissions: ["UseGetRolePermissions"],
}

export const useGetRolePermissions = () =>
  useQuery({
    queryKey: ROLE_PERMISSION_QUERY_KEYS.UseGetRolePermissions,
    queryFn: rolePermissionService.get,
  })

export const useUpdateRolePermissions = (options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: rolePermissionService.update,
    onSuccess: (saved) =>
      queryClient.setQueryData(ROLE_PERMISSION_QUERY_KEYS.UseGetRolePermissions, saved),
    // Refused because someone else saved first: show what they saved.
    onError: () =>
      queryClient.invalidateQueries({
        queryKey: ROLE_PERMISSION_QUERY_KEYS.UseGetRolePermissions,
      }),
    meta: options?.meta,
  })
}
