import { useState } from "react"
import { createFileRoute, Link } from "@tanstack/react-router"
import { Group, Plus } from "lucide-react"
import { toast } from "sonner"

import type { VariableGroup, VariableGroupScope } from "@/@types/models"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { DataListCard, ListPage } from "@/components/shared/data-list"
import { IconButton } from "@/components/shared/icon-button"
import { LoadingSkeleton } from "@/components/shared/loading-skeleton"
import { PageCount, PageHeader } from "@/components/shared/page-header"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { VariableGroupDialog } from "@/components/variable-groups/variable-group-dialog"
import { useDeleteVariableGroup, useGetVariableGroupList } from "@/hooks/api/use-variable-group"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { STICKY_HEADER } from "@/lib/data-list"

export const Route = createFileRoute("/_app/variable-groups/")({
  component: VariableGroupsPage,
})

const SKELETON_ROWS = 3
const COLUMNS = 7

/** Why a group cannot be deleted, or null when it can (the Api refuses the same cases). */
function deleteBlocker(group: VariableGroup): string | null {
  if (group.isDefault) return "The default group cannot be deleted."
  if (group.variableCount + group.secretCount > 0)
    return `Holds ${group.variableCount} variable(s) and ${group.secretCount} secret(s): delete them first.`
  if (group.usedBy.length > 0)
    return `Attached to ${group.usedBy.map((u) => u.appName).join(", ")}: detach it first.`
  return null
}

/** One scope as "cluster / namespace pattern", with its environment when it names one. */
function scopeLabel(scope: VariableGroupScope) {
  const place = `${scope.clusterName ?? "Any cluster"} / ${scope.namespacePattern}`
  return scope.environmentName ? `${place} · ${scope.environmentName}` : place
}

/**
 * Variable groups (docs/api/secrets.md "Variable groups"): named sets of variables and secrets that applications attach
 * in order (the last group holding a name wins). Scopes limit where a group may be used. Small list, not paged.
 */
function VariableGroupsPage() {
  const workspaceId = useWorkspaceId()
  const { data, isLoading, error } = useGetVariableGroupList(workspaceId)
  const remove = useDeleteVariableGroup(workspaceId)
  const [creating, setCreating] = useState(false)
  const [editing, setEditing] = useState<VariableGroup | null>(null)
  const [deleting, setDeleting] = useState<VariableGroup | null>(null)
  const groups = data ?? []

  return (
    <ListPage>
      <PageHeader
        divider={false}
        title="Variable groups"
        meta={<PageCount>{data ? `${data.length} groups` : "…"}</PageCount>}
        description="A group holds variables and secrets, usually one group per environment. Applications attach groups in order; for a name held by several attached groups, the last one wins. Scopes limit which clusters, namespaces and environments may use a group."
        actions={
          <Button onClick={() => setCreating(true)}>
            <Plus data-icon="inline-start" />
            New group
          </Button>
        }
      />

      {error && (
        <div
          role="alert"
          className="shrink-0 rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
        >
          {getErrorMessage(error)}
        </div>
      )}

      <DataListCard>
        <Table containerClassName="md:h-full md:overflow-auto">
          <TableHeader className={STICKY_HEADER}>
            <TableRow>
              <TableHead className="px-4">Name</TableHead>
              <TableHead className="px-4">Description</TableHead>
              <TableHead className="px-4 text-right">Variables</TableHead>
              <TableHead className="px-4 text-right">Secrets</TableHead>
              <TableHead className="px-4">Usable in</TableHead>
              <TableHead className="px-4">Attached to</TableHead>
              <TableHead className="px-4 text-right">Actions</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {isLoading || !workspaceId ? (
              <LoadingSkeleton
                type="table"
                columns={COLUMNS}
                rows={SKELETON_ROWS}
                cellClassName="px-4"
                actions
              />
            ) : groups.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={COLUMNS} className="py-12 text-center text-muted-foreground">
                  <div className="mx-auto max-w-xs space-y-3 whitespace-normal">
                    <div className="mx-auto flex size-10 items-center justify-center rounded-full bg-muted">
                      <Group className="size-5" />
                    </div>
                    <p className="text-sm font-semibold text-foreground">No variable groups</p>
                  </div>
                </TableCell>
              </TableRow>
            ) : (
              groups.map((group) => {
                const blocker = deleteBlocker(group)
                return (
                  <TableRow key={group.id}>
                    <TableCell className="px-4 py-3">
                      <div className="flex items-center gap-2">
                        <span className="font-mono font-semibold">{group.name}</span>
                        {group.isDefault && <ToneBadge tone="muted">default</ToneBadge>}
                      </div>
                    </TableCell>
                    <TableCell className="max-w-56 truncate px-4 text-subtle-foreground">
                      {group.description ?? "—"}
                    </TableCell>
                    <TableCell className="px-4 text-right tabular-nums">
                      <Link
                        to="/variables"
                        search={{ group: group.id }}
                        aria-label={`${group.variableCount} variables in ${group.name}`}
                        className="hover:underline"
                      >
                        {group.variableCount}
                      </Link>
                    </TableCell>
                    <TableCell className="px-4 text-right tabular-nums">
                      <Link
                        to="/secrets"
                        search={{ group: group.id }}
                        aria-label={`${group.secretCount} secrets in ${group.name}`}
                        className="hover:underline"
                      >
                        {group.secretCount}
                      </Link>
                    </TableCell>
                    <TableCell className="px-4 text-subtle-foreground">
                      {group.scopes.length === 0 ? (
                        "Anywhere"
                      ) : (
                        <div className="flex flex-col gap-0.5">
                          {group.scopes.map((scope, index) => (
                            <span key={index} className="font-mono text-xs">
                              {scopeLabel(scope)}
                            </span>
                          ))}
                        </div>
                      )}
                    </TableCell>
                    <TableCell className="px-4">
                      {group.usedBy.length === 0 ? (
                        <span className="text-muted-foreground">—</span>
                      ) : (
                        <div className="flex flex-wrap gap-1.5">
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
                    </TableCell>
                    <TableCell className="px-4 text-right">
                      <div className="flex justify-end gap-1">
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
                    </TableCell>
                  </TableRow>
                )
              })
            )}
          </TableBody>
        </Table>
      </DataListCard>

      <VariableGroupDialog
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
    </ListPage>
  )
}
