import { useState } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { KeyRound, Plus } from "lucide-react"
import { toast } from "sonner"
import { z } from "zod"

import type { WorkspaceSecret } from "@/@types/models"
import { CreateSecretDialog } from "@/components/secrets/create-secret-dialog"
import { EditSecretDialog } from "@/components/secrets/edit-secret-dialog"
import { SecretGroupsSheet } from "@/components/secrets/secret-groups-sheet"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { IconButton } from "@/components/shared/icon-button"
import { DataListCard, ListPage } from "@/components/shared/data-list"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { useDeleteSecret, useGetSecretList } from "@/hooks/api/use-secret"
import { useGetSecretGroupList } from "@/hooks/api/use-secret-group"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { STICKY_HEADER } from "@/lib/data-list"
import { formatAgo } from "@/lib/format"
import { secretReference } from "@/lib/secret-name"
import { PageHeader, PageCount } from "@/components/shared/page-header"

const searchSchema = z.object({
  /** The group filter (a group id); every group when unset. */
  group: z.string().optional().catch(undefined),
})

export const Route = createFileRoute("/_app/secrets/")({
  validateSearch: searchSchema,
  component: SecretsPage,
})

const SKELETON_ROWS = 3
const COLUMNS = 7
/** Group filter value: every group. */
const ALL_GROUPS = "all"

/**
 * Workspace secrets (docs/api/secrets.md). The list is small and not paged: one row per secret (a name may exist in
 * several groups), values never shown. Filter by group; "Groups" manages them.
 */
function SecretsPage() {
  const workspaceId = useWorkspaceId()
  const { data, isLoading, error } = useGetSecretList(workspaceId)
  const remove = useDeleteSecret(workspaceId)
  const [creating, setCreating] = useState(false)
  const [editing, setEditing] = useState<WorkspaceSecret | null>(null)
  const [deleting, setDeleting] = useState<WorkspaceSecret | null>(null)
  const [managingGroups, setManagingGroups] = useState(false)
  const navigate = useNavigate()
  const groupFilter = Route.useSearch().group ?? ALL_GROUPS
  const setGroupFilter = (group: string) =>
    void navigate({
      to: ".",
      search: { group: group === ALL_GROUPS ? undefined : group },
      replace: true,
    })
  const { data: groups } = useGetSecretGroupList(workspaceId)
  const groupItems = [
    { value: ALL_GROUPS, label: "All groups" },
    ...(groups ?? []).map((g) => ({ value: g.id, label: g.name })),
  ]
  const secrets = (data ?? []).filter(
    (s) => groupFilter === ALL_GROUPS || s.groupId === groupFilter
  )

  return (
    <ListPage>
      <PageHeader
        divider={false}
        title="Secrets"
        meta={<PageCount>{data ? `${data.length} secrets` : "…"}</PageCount>}
        description={
          <>
            Passwords and keys applications reference as{" "}
            <code className="font-mono">{secretReference("NAME")}</code>. Stored encrypted; values
            are never shown again.
          </>
        }
        actions={
          <>
            <Select
              items={groupItems}
              value={groupFilter}
              onValueChange={(v) => v && setGroupFilter(v)}
            >
              <SelectTrigger className="w-44" aria-label="Group">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {groupItems.map((g) => (
                  <SelectItem key={g.value} value={g.value}>
                    {g.label}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
            <Button variant="outline" onClick={() => setManagingGroups(true)}>
              Groups
            </Button>
            <Button onClick={() => setCreating(true)}>
              <Plus data-icon="inline-start" />
              New secret
            </Button>
          </>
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
              <TableHead className="px-4">Group</TableHead>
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
                      <div className="h-4 w-20 rounded-md bg-muted" />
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
                    <p className="text-sm font-semibold text-foreground">
                      {groupFilter === ALL_GROUPS ? "No secrets yet" : "No secrets in this group"}
                    </p>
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
                    <TableCell className="px-4 font-mono text-subtle-foreground">
                      {secret.groupName}
                    </TableCell>
                    <TableCell className="max-w-64 truncate px-4 text-subtle-foreground">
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
                        <IconButton
                          icon="edit"
                          label={`Edit ${secret.name}`}
                          onClick={() => setEditing(secret)}
                        />
                        <IconButton
                          icon="delete"
                          label={`Delete ${secret.name}`}
                          tone="danger"
                          disabled={secret.usedBy.length > 0}
                          title={
                            secret.usedBy.length > 0
                              ? `Used by ${secret.usedBy.map((u) => u.appName).join(", ")}: remove the references first.`
                              : undefined
                          }
                          onClick={() => setDeleting(secret)}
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

      <CreateSecretDialog
        open={creating}
        onOpenChange={setCreating}
        workspaceId={workspaceId}
        groupId={groupFilter === ALL_GROUPS ? undefined : groupFilter}
      />
      <SecretGroupsSheet
        open={managingGroups}
        onOpenChange={setManagingGroups}
        workspaceId={workspaceId}
      />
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
