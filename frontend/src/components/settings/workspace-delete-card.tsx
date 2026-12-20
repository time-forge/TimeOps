import { useState } from "react"

import type { Workspace } from "@/@types/models"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { Button } from "@/components/ui/button"
import { Card, CardAction, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { isSystemAdmin, useGetMe } from "@/hooks/api/use-auth"
import { useDeleteWorkspace } from "@/hooks/api/use-workspace"
import { DEFAULT_WORKSPACE_SLUG } from "@/hooks/use-workspace-id"
import { loadPage } from "@/lib/workspace-url"

/**
 * Settings → General, system admins only (the Api requires it): delete the workspace, never the default one. Then the
 * page loads the default workspace.
 */
export function WorkspaceDeleteCard({
  workspace,
  onNavigate = loadPage,
}: {
  workspace: Workspace
  onNavigate?: (href: string) => void
}) {
  const systemAdmin = isSystemAdmin(useGetMe().data)
  const remove = useDeleteWorkspace(workspace.id)
  const [confirming, setConfirming] = useState(false)
  if (!systemAdmin) return null
  const isDefault = workspace.slug === DEFAULT_WORKSPACE_SLUG

  return (
    <Card>
      <CardHeader>
        <CardTitle>Delete workspace</CardTitle>
        <CardDescription>
          {isDefault
            ? "The default workspace cannot be deleted: addresses without /w/… open it."
            : "Removes the workspace and everything TimeOps keeps for it. What runs on your servers and clusters keeps running."}
        </CardDescription>
        {!isDefault && (
          <CardAction>
            <Button variant="destructive" onClick={() => setConfirming(true)}>
              Delete workspace
            </Button>
          </CardAction>
        )}
      </CardHeader>
      {!isDefault && (
        <ConfirmDialog
          open={confirming}
          onOpenChange={setConfirming}
          destructive
          title={`Delete workspace ${workspace.name}?`}
          subtitle="This action cannot be undone."
          description={
            <>
              TimeOps forgets its servers, Docker hosts, clusters, applications, runs and logs,
              credentials, secrets, variables, environments and domains. Containers, Kubernetes
              resources and files on your servers and clusters are <strong>not</strong> removed:
              they keep running, and nothing manages them any more. Uninstall what you no longer
              need first.
            </>
          }
          confirmText={workspace.name}
          confirmLabel="Delete"
          pendingLabel="Deleting…"
          isPending={remove.isPending || remove.isSuccess}
          onConfirm={() => remove.mutate(undefined, { onSuccess: () => onNavigate("/") })}
        />
      )}
    </Card>
  )
}
