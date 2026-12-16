import type { ApiResponse } from "@/@types/common"
import type { RolePermissions, UpdateRolePermissionsRequest } from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const url = "/v1/admin/roles/user/permissions"

/** What the role `user` may do in every workspace, system admins only (docs/api/permissions.md). */
export const rolePermissionService = {
  get: () => api.get<ApiResponse<RolePermissions>>(url).then((res) => unwrapApiResponse(res.data)),
  update: (request: UpdateRolePermissionsRequest) =>
    api.put<ApiResponse<RolePermissions>>(url, request).then((res) => unwrapApiResponse(res.data)),
}
