import type { ApiResponse } from "@/@types/common"
import type { AuditEventPage, AuditEventQuery } from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

/** The workspace's audit trail (docs/api/audit.md): newest first, one page per cursor. */
export const auditService = {
  getPage: (workspaceId: string, query: AuditEventQuery) =>
    api
      .get<ApiResponse<AuditEventPage>>(`/v1/workspaces/${workspaceId}/audit-events`, {
        params: query,
      })
      .then((res) => unwrapApiResponse(res.data)),
}
