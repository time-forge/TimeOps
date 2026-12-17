import { createFileRoute } from "@tanstack/react-router"

import { SecurityRuleForm } from "@/components/security-rules/security-rule-form"
import { SecurityRulePage } from "@/components/security-rules/security-rule-page"
import { EmptyState, QueryState } from "@/components/shared/query-state"
import { useGetSecurityRuleList } from "@/hooks/api/use-security-rule"
import { requireSystemAdmin } from "@/lib/require-system-admin"

export const Route = createFileRoute("/_app/settings_/security-rules/$ruleId")({
  beforeLoad: requireSystemAdmin,
  component: EditSecurityRulePage,
})

function EditSecurityRulePage() {
  const { ruleId } = Route.useParams()
  const { data, error, isFetchedAfterMount } = useGetSecurityRuleList({ refetchOnMount: "always" })
  // The form keeps the rule it starts with (its change token too): never start from a cached, older one.
  const loaded = isFetchedAfterMount && data
  const rule = loaded ? data.items.find((item) => item.id === ruleId) : undefined

  if (rule) return <SecurityRuleForm key={rule.id} kind={rule.kind} rule={rule} />
  return (
    <SecurityRulePage title="Security rule" description="A saved change applies at once.">
      {loaded ? (
        <EmptyState title="Rule not found" description="Someone may have deleted it." />
      ) : (
        <QueryState isLoading={!error} error={error} />
      )}
    </SecurityRulePage>
  )
}
