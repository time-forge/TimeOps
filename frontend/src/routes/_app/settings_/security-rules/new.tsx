import { createFileRoute } from "@tanstack/react-router"

import { SecurityRuleForm } from "@/components/security-rules/security-rule-form"
import { requireSystemAdmin } from "@/lib/require-system-admin"

export const Route = createFileRoute("/_app/settings_/security-rules/new")({
  beforeLoad: requireSystemAdmin,
  component: () => <SecurityRuleForm />,
})
