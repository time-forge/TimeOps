import type { ApiResponse } from "@/@types/common"
import type {
  NavigationSettings,
  UpdateNavigationSettingsRequest,
  Workspace,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const navigationUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/settings/navigation`

export const workspaceService = {
  getList: () =>
    api.get<ApiResponse<Workspace[]>>("/v1/workspaces").then((res) => unwrapApiResponse(res.data)),
  /** Settings → Navigation of a workspace (docs/api/settings.md). */
  getNavigation: (workspaceId: string) =>
    api
      .get<ApiResponse<NavigationSettings>>(navigationUrl(workspaceId))
      .then((res) => unwrapApiResponse(res.data)),
  updateNavigation: (workspaceId: string, request: UpdateNavigationSettingsRequest) =>
    api
      .put<ApiResponse<NavigationSettings>>(navigationUrl(workspaceId), request)
      .then((res) => unwrapApiResponse(res.data)),
}
