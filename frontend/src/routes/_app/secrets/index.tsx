import { useState } from "react"
import { Link, createFileRoute } from "@tanstack/react-router"
import { KeyRound, Pencil, Plus, Trash2 } from "lucide-react"
import { toast } from "sonner"

import type { WorkspaceSecret } from "@/@types/models"
import { CreateSecretDialog } from "@/components/secrets/create-secret-dialog"
import { EditSecretDialog } from "@/components/secrets/edit-secret-dialog"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { DataListCard, ListPage } from "@/components/shared/data-list"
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
import { useDeleteSecret, useGetSecretList } from "@/hooks/api/use-secret"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { STICKY_HEADER } from "@/lib/data-list"
import { formatAgo } from "@/lib/format"
import { secretReference } from "@/lib/secret-name"

export const Route = createFileRoute("/_app/secrets/")({
  component: SecretsPage,
})

const SKELETON_ROWS = 3
const COLUMNS = 6

/**
 * Workspace secrets (docs/api/secrets.md). The list is small and not paged: one row per name, values never shown.
 */
function SecretsPage() {
  const workspaceId = useWorkspaceId()
  const { data, isLoading, error } = useGetSecretList(workspaceId)
  const remove = useDeleteSecret(workspaceId)
  const [creating, setCreating] = useState(false)
  const [editing, setEditing] = useState<WorkspaceSecret | null>(null)
  const [deleting, setDeleting] = useState<WorkspaceSecret | null>(null)
  const secrets = data ?? []

  return (
    <ListPage>
      <div className="flex shrink-0 flex-col justify-between gap-3 border-b pb-3 sm:flex-row sm:items-center">
        <div>
          <div className="flex items-center gap-2.5">
            <h1 className="text-xl font-bold tracking-tight">Secrets</h1>
            <span className="rounded-full border bg-muted px-2 py-0.5 font-mono text-[11px] text-muted-foreground">
              {data ? `${data.length} secrets` : "…"}
            </span>
          </div>
          <p className="mt-1 text-xs text-muted-foreground">
            Passwords and keys applications reference as{" "}
            <code className="font-mono">{secretReference("NAME")}</code>. Stored encrypted; values
            are never shown again.
          </p>
        </div>
        <Button onClick={() => setCreating(true)}>
          <Plus data-icon="inline-start" />
          New secret
        </Button>
      </div>

      {error && (
        <div
          role="alert"
          className="shrink-0 rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
        >
          {getErrorMessage(error)}
        </div>
      )}

      <DataListCard>
        <Table className="text-xs" containerClassName="md:h-full md:overflow-auto">
          <TableHeader className={STICKY_HEADER}>
            <TableRow className="bg-muted/50 text-[11px] hover:bg-muted/50">
              <TableHead className="px-4">Name</TableHead>
              <TableHead className="px-4">Description</TableHead>
              <TableHead className="px-4">Version</TableHead>
              <TableHead className="px-4">Updated</TableHead>
              <TableHead className="px-4">Used by</TableHead>
              <TableHead className="px-4 text-right">Actions</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {isLoading || !workspaceId ? (
              Array.from({ length: SKELETON_ROWS }).map((_, i) => (
                <TableRow key={i} className="animate-pulse">
                  {Array.from({ length: COLUMNS }).map((__, j) => (
                    <TableCell key={j} className="px-4 py-3.5">
                      <div className="h-4 w-20 rounded bg-muted" />
                    </TableCell>
                  ))}
                </TableRow>
              ))
            ) : secrets.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={COLUMNS} className="py-12 text-center text-muted-foreground">
                  <div className="mx-auto max-w-xs space-y-3 whitespace-normal">
                    <div className="mx-auto flex size-10 items-center justify-center rounded-full bg-muted">
                      <KeyRound className="size-5" />
                    </div>
                    <p className="text-sm font-semibold text-foreground">No secrets yet</p>
                    <p className="text-xs">
                      Add a password or key, then reference it from an application's values or its
                      Secret manifests.
                    </p>
                  </div>
                </TableCell>
              </TableRow>
            ) : (
              secrets.map((secret) => {
                const behind = secret.usedBy.filter(
                  (u) => u.appliedVersion !== null && u.appliedVersion !== secret.version
                ).length
                return (
                  <TableRow key={secret.id}>
                    <TableCell className="px-4 py-3 font-mono font-semibold">
                      {secret.name}
                    </TableCell>
                    <TableCell className="max-w-64 truncate px-4 text-muted-foreground">
                      {secret.description ?? "—"}
                    </TableCell>
                    <TableCell className="px-4">
                      <ToneBadge tone="muted">v{secret.version}</ToneBadge>
                    </TableCell>
                    <TableCell className="px-4 text-muted-foreground">
                      {formatAgo(secret.updatedAt ?? secret.createdAt)} by{" "}
                      {secret.updatedBy ?? secret.createdBy}
                    </TableCell>
                    <TableCell className="px-4">
                      {secret.usedBy.length === 0 ? (
                        <span className="text-muted-foreground">—</span>
                      ) : (
                        <div className="flex flex-wrap items-center gap-1.5">
                          {secret.usedBy.map((u) => (
                            <Link
                              key={u.appId}
                              to="/applications/$appId"
                              params={{ appId: u.appId }}
                              className="hover:underline"
                            >
                              {u.appName}
                            </Link>
                          ))}
                          {behind > 0 && <ToneBadge tone="warning">{behind} need apply</ToneBadge>}
                        </div>
                      )}
                    </TableCell>
                    <TableCell className="px-4 text-right">
                      <div className="flex justify-end gap-1">
                        <Button
                          variant="ghost"
                          size="icon-sm"
                          aria-label={`Edit ${secret.name}`}
                          onClick={() => setEditing(secret)}
                        >
                          <Pencil />
                        </Button>
                        <Button
                          variant="ghost"
                          size="icon-sm"
                          aria-label={`Delete ${secret.name}`}
                          disabled={secret.usedBy.length > 0}
                          title={
                            secret.usedBy.length > 0
                              ? `Used by ${secret.usedBy.map((u) => u.appName).join(", ")}: remove the references first.`
                              : undefined
                          }
                          onClick={() => setDeleting(secret)}
                        >
                          <Trash2 />
                        </Button>
                      </div>
                    </TableCell>
                  </TableRow>
                )
              })
            )}
          </TableBody>
        </Table>
      </DataListCard>

      <CreateSecretDialog open={creating} onOpenChange={setCreating} workspaceId={workspaceId} />
      <EditSecretDialog
        secret={editing}
        onOpenChange={(open) => !open && setEditing(null)}
        workspaceId={workspaceId}
      />
      <ConfirmDialog
        open={deleting !== null}
        onOpenChange={(open) => !open && setDeleting(null)}
        destructive
        title={`Delete ${deleting?.name ?? ""}`}
        description="The value is deleted for good. No application references it, so nothing deployed changes."
        confirmLabel="Delete"
        pendingLabel="Deleting…"
        confirmText={deleting?.name}
        isPending={remove.isPending}
        onConfirm={() =>
          deleting &&
          remove.mutate(deleting.id, {
            onSuccess: () => {
              toast.success(`Secret ${deleting.name} deleted`)
              setDeleting(null)
            },
          })
        }
      />
    </ListPage>
  )
}
