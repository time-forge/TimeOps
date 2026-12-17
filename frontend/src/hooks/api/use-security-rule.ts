import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { UpdateSecurityRuleRequest } from "@/@types/models"
import type { ActionOptions } from "@/lib/action"
import { securityRuleService } from "@/services/api/security-rule-service"

export const SECURITY_RULE_QUERY_KEYS = {
  UseGetSecurityRuleList: ["UseGetSecurityRuleList"],
}

/**
 * Every rule: at most 50 and the system rules, so one rule is read from the list too.
 * `refetchOnMount: "always"` also reads it again when the cached list is still fresh (a form that starts from it).
 */
export const useGetSecurityRuleList = (options?: { refetchOnMount: "always" }) =>
  useQuery({
    queryKey: SECURITY_RULE_QUERY_KEYS.UseGetSecurityRuleList,
    queryFn: securityRuleService.getList,
    ...options,
  })

/** Also after a refusal: someone else changed or deleted the rule, so show what there is now. */
const useInvalidateRules = () => {
  const queryClient = useQueryClient()
  return () =>
    queryClient.invalidateQueries({ queryKey: SECURITY_RULE_QUERY_KEYS.UseGetSecurityRuleList })
}

export const useCreateSecurityRule = (options?: ActionOptions) => {
  const invalidate = useInvalidateRules()
  return useMutation({
    mutationFn: securityRuleService.create,
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useUpdateSecurityRule = (options?: ActionOptions) => {
  const invalidate = useInvalidateRules()
  return useMutation({
    mutationFn: ({ ruleId, request }: { ruleId: string; request: UpdateSecurityRuleRequest }) =>
      securityRuleService.update(ruleId, request),
    onSettled: invalidate,
    meta: options?.meta,
  })
}

export const useDeleteSecurityRule = (options?: ActionOptions) => {
  const invalidate = useInvalidateRules()
  return useMutation({
    mutationFn: securityRuleService.remove,
    onSettled: invalidate,
    meta: options?.meta,
  })
}
