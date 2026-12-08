import { toast } from "sonner"

import type { RuntimeMode } from "@/@types/models"
import { ErrorBanner } from "@/components/shared/error-banner"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { Skeleton } from "@/components/ui/skeleton"
import { Spinner } from "@/components/ui/spinner"
import {
  useGetNavigationSettings,
  useUpdateNavigationSettings,
} from "@/hooks/api/use-navigation-settings"
import { getErrorCode, getErrorMessage } from "@/lib/api-response"
import { RUNTIME_MODES } from "@/lib/runtime-mode"

/**
 * Settings → Navigation: the workspace's runtime mode (spec 2026-12-08-settings-table-design). Admins change it
 * for the whole team; other users see it read-only. It only shows or hides menus.
 */
export function NavigationCard({
  workspaceId,
  canEdit,
}: {
  workspaceId?: string
  canEdit: boolean
}) {
  const { data, isLoading, error } = useGetNavigationSettings(workspaceId)
  const update = useUpdateNavigationSettings(workspaceId)
  const current = data?.runtimeMode

  const choose = (mode: RuntimeMode) => {
    if (!canEdit || mode === current || update.isPending) return
    update.mutate(
      // The token read with the settings: a change saved meanwhile by someone else answers 409 (toast, reload).
      { runtimeMode: mode, changeToken: data?.changeToken ?? null },
      {
        onSuccess: (saved) =>
          toast.success(
            `Navigation shows ${RUNTIME_MODES.find((m) => m.value === saved.runtimeMode)?.label ?? saved.runtimeMode}`
          ),
      }
    )
  }

  return (
    <Card className="max-w-2xl">
      <CardHeader>
        <CardTitle>Navigation</CardTitle>
        <CardDescription>
          Show the menus of the runtimes this workspace uses. Hidden menus keep their data, and
          links to their pages still open.
          {!canEdit && " Only admins can change it."}
        </CardDescription>
      </CardHeader>
      <CardContent>
        {error ? (
          <ErrorBanner code={getErrorCode(error) ?? null} message={getErrorMessage(error)} />
        ) : isLoading || !data ? (
          <Skeleton className="h-20 w-full rounded-xl" />
        ) : (
          <div className="space-y-2">
            <div role="radiogroup" aria-label="Runtime mode" className="flex flex-wrap gap-2">
              {RUNTIME_MODES.map((mode) => {
                const selected = mode.value === current
                return (
                  <Button
                    key={mode.value}
                    role="radio"
                    aria-checked={selected}
                    variant={selected ? "default" : "outline"}
                    disabled={!canEdit || update.isPending}
                    onClick={() => choose(mode.value)}
                  >
                    {update.isPending && update.variables?.runtimeMode === mode.value && (
                      <Spinner />
                    )}
                    {mode.label}
                  </Button>
                )
              })}
            </div>
            <p className="text-xs text-muted-foreground">
              {RUNTIME_MODES.find((m) => m.value === current)?.description}
            </p>
          </div>
        )}
      </CardContent>
    </Card>
  )
}
