import { useState } from "react"
import { Link } from "@tanstack/react-router"
import { toast } from "sonner"

import type { SecretGroup } from "@/@types/models"
import { SecretGroupDialog } from "@/components/secrets/secret-group-dialog"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { IconButton } from "@/components/shared/icon-button"
import { Icon } from "@/components/shared/icons"
import { QueryState } from "@/components/shared/query-state"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetHeader,
  SheetTitle,
} from "@/components/ui/sheet"
import { useDeleteSecretGroup, useGetSecretGroupList } from "@/hooks/api/use-secret-group"

/** Why a group cannot be deleted, or null when it can. */
function deleteBlocker(group: SecretGroup): string | null {
  if (group.isDefault) return "The default group cannot be deleted."
  if (group.variableCount + group.secretCount > 0)
    return `Holds ${group.variableCount} variable(s) and ${group.secretCount} secret(s): delete them first.`
  if (group.usedBy.length > 0)
    return `Attached to ${group.usedBy.map((u) => u.appName).join(", ")}: detach it first.`
  return null
}

/** Variable groups (code: secret groups) of the workspace: scopes ("where it can be used"), variable and secret counts, attached applications. */
export function SecretGroupsSheet({
  open,
  onOpenChange,
  workspaceId,
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  workspaceId?: string
}) {
  const { data, isLoading, error } = useGetSecretGroupList(workspaceId)
  const remove = useDeleteSecretGroup(workspaceId)
  const [editing, setEditing] = useState<SecretGroup | null>(null)
  const [creating, setCreating] = useState(false)
  const [deleting, setDeleting] = useState<SecretGroup | null>(null)

  return (
    <>
      <Sheet open={open} onOpenChange={onOpenChange}>
        <SheetContent className="w-full gap-0 data-[side=right]:w-full data-[side=right]:sm:max-w-xl">
          <SheetHeader className="border-b">
            <SheetTitle>Variable groups</SheetTitle>
            <SheetDescription>
              A group holds variables and secrets. Applications attach groups in order; for a name
              held by several attached groups, the last one wins. Scopes limit which clusters and
              namespaces may use a group.
            </SheetDescription>
            <div>
              <Button size="sm" onClick={() => setCreating(true)}>
                <Icon name="add" data-icon="inline-start" />
                New group
              </Button>
            </div>
          </SheetHeader>
          <div className="flex-1 space-y-3 overflow-y-auto p-4">
            <QueryState isLoading={isLoading} error={error} />
            {(data ?? []).map((group) => {
              const blocker = deleteBlocker(group)
              return (
                <div key={group.id} className="space-y-2 rounded-lg border p-3 text-xs">
                  <div className="flex items-start justify-between gap-2">
                    <div className="min-w-0 space-y-1">
                      <div className="flex flex-wrap items-center gap-2">
                        <span className="font-mono text-sm font-semibold">{group.name}</span>
                        {group.isDefault && <ToneBadge tone="muted">default</ToneBadge>}
                        <ToneBadge tone="muted">{group.variableCount} variables</ToneBadge>
                        <ToneBadge tone="muted">{group.secretCount} secrets</ToneBadge>
                      </div>
                      {group.description && (
                        <p className="text-muted-foreground">{group.description}</p>
                      )}
                    </div>
                    <div className="flex shrink-0 gap-1">
                      <IconButton
                        icon="edit"
                        label={`Edit ${group.name}`}
                        onClick={() => setEditing(group)}
                      />
                      <IconButton
                        icon="delete"
                        label={blocker ?? `Delete ${group.name}`}
                        tone="danger"
                        disabled={blocker !== null}
                        onClick={() => setDeleting(group)}
                      />
                    </div>
                  </div>
                  <div className="text-muted-foreground">
                    <span className="font-medium text-foreground">Usable in: </span>
                    {group.scopes.length === 0
                      ? "anywhere"
                      : group.scopes
                          .map((s) => `${s.clusterName ?? "any cluster"} / ${s.namespacePattern}`)
                          .join(", ")}
                  </div>
                  {group.usedBy.length > 0 && (
                    <div className="flex flex-wrap gap-1.5 text-muted-foreground">
                      <span className="font-medium text-foreground">Attached to:</span>
                      {group.usedBy.map((u) => (
                        <Link
                          key={u.appId}
                          to="/applications/$appId"
                          params={{ appId: u.appId }}
                          className="hover:underline"
                        >
                          {u.appName}
                        </Link>
                      ))}
                    </div>
                  )}
                </div>
              )
            })}
          </div>
        </SheetContent>
      </Sheet>

      <SecretGroupDialog
        key={editing?.id ?? (creating ? "new" : "closed")}
        open={creating || editing !== null}
        group={editing}
        workspaceId={workspaceId}
        onOpenChange={(next) => {
          if (next) return
          setCreating(false)
          setEditing(null)
        }}
      />
      <ConfirmDialog
        open={deleting !== null}
        onOpenChange={(next) => !next && setDeleting(null)}
        destructive
        title={`Delete group ${deleting?.name ?? ""}`}
        description="The group is empty and no application attaches it."
        confirmLabel="Delete"
        pendingLabel="Deleting…"
        confirmText={deleting?.name}
        isPending={remove.isPending}
        onConfirm={() =>
          deleting &&
          remove.mutate(deleting.id, {
            onSuccess: () => {
              toast.success(`Group ${deleting.name} deleted`)
              setDeleting(null)
            },
          })
        }
      />
    </>
  )
}
