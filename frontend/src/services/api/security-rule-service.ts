import type { ApiResponse } from "@/@types/common"
import type {
  CreateSecurityRuleRequest,
  SecurityRule,
  SecurityRuleList,
  UpdateSecurityRuleRequest,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const rulesUrl = "/v1/security-rules"

/** Rules for the requests to TimeOps itself, system admins only (docs/api/security-rules.md). */
export const securityRuleService = {
  getList: () =>
    api.get<ApiResponse<SecurityRuleList>>(rulesUrl).then((res) => unwrapApiResponse(res.data)),
  create: (request: CreateSecurityRuleRequest) =>
    api
      .post<ApiResponse<SecurityRule>>(rulesUrl, request)
      .then((res) => unwrapApiResponse(res.data)),
  update: (ruleId: string, request: UpdateSecurityRuleRequest) =>
    api
      .put<ApiResponse<SecurityRule>>(`${rulesUrl}/${ruleId}`, request)
      .then((res) => unwrapApiResponse(res.data)),
  remove: async (ruleId: string): Promise<void> => {
    await api.delete(`${rulesUrl}/${ruleId}`)
  },
}
