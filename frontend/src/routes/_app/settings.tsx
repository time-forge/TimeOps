import { createFileRoute } from "@tanstack/react-router"

import { ApiTokensCard } from "@/components/api-tokens/api-tokens-card"
import { PageHeader } from "@/components/shared/page-header"
import { ToneBadge } from "@/components/shared/status"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { useMocks } from "@/lib/env"

export const Route = createFileRoute("/_app/settings")({
  component: SettingsPage,
})

function SettingsPage() {
  return (
    <div className="space-y-5 p-5">
      <PageHeader title="Settings" />
      <ApiTokensCard />
      <Card className="max-w-2xl">
        <CardHeader>
          <CardTitle>Data source</CardTitle>
          <CardDescription>
            {useMocks
              ? "Pages read in-memory mock data (VITE_USE_MOCKS=true in development)."
              : "Pages read from the TimeOps Api."}
          </CardDescription>
        </CardHeader>
        <CardContent>
          <ToneBadge tone={useMocks ? "warning" : "success"}>{useMocks ? "mock" : "api"}</ToneBadge>
        </CardContent>
      </Card>
    </div>
  )
}
