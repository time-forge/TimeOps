import { createFileRoute } from "@tanstack/react-router"
import { z } from "zod"

import { SecurityRuleForm } from "@/components/security-rules/security-rule-form"
import { requireSystemAdmin } from "@/lib/require-system-admin"

export const Route = createFileRoute("/_app/settings_/security-rules/new")({
  validateSearch: z.object({ kind: z.enum(["custom", "rate_limit"]).catch("rate_limit") }),
  beforeLoad: requireSystemAdmin,
  component: NewSecurityRulePage,
})

function NewSecurityRulePage() {
  const { kind } = Route.useSearch()
  // Another kind is another form: nothing typed for one fits the other.
  return <SecurityRuleForm key={kind} kind={kind} />
}
