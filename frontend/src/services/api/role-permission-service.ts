import type { ApiResponse } from "@/@types/common"
import type { RolePermissions, UpdateRolePermissionsRequest } from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

/** The system role `user` has the same id in every installation (TimeOps.Domains WorkspaceRoles). */
const USER_ROLE_ID = "019b2000-0000-7000-8000-000000000002"
const url = `/v1/admin/roles/${USER_ROLE_ID}/permissions`

/** What the role `user` may do in every workspace, system admins only (docs/api/permissions.md). */
export const rolePermissionService = {
  get: () => api.get<ApiResponse<RolePermissions>>(url).then((res) => unwrapApiResponse(res.data)),
  update: (request: UpdateRolePermissionsRequest) =>
    api.put<ApiResponse<RolePermissions>>(url, request).then((res) => unwrapApiResponse(res.data)),
}
