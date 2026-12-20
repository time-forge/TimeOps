import { useState } from "react"
import { createFileRoute, useNavigate } from "@tanstack/react-router"
import { Plus, Variable } from "lucide-react"
import { toast } from "sonner"
import { z } from "zod"

import type { WorkspaceVariable } from "@/@types/models"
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
import { CreateVariableDialog } from "@/components/variables/create-variable-dialog"
import { EditVariableDialog } from "@/components/variables/edit-variable-dialog"
import { VariableUsageName } from "@/components/variables/variable-usage-name"
import { useGetSecretGroupList } from "@/hooks/api/use-secret-group"
import { useDeleteVariable, useGetVariableList } from "@/hooks/api/use-variable"
import { useCopy } from "@/hooks/use-copy"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { STICKY_HEADER } from "@/lib/data-list"
import { formatAgo } from "@/lib/format"
import { variableReference } from "@/lib/variable-name"
import { PageHeader, PageCount } from "@/components/shared/page-header"
import { LoadingSkeleton } from "@/components/shared/loading-skeleton"

const searchSchema = z.object({
  /** The group filter (a group id); every group when unset. */
  group: z.string().optional().catch(undefined),
})

export const Route = createFileRoute("/_app/variables/")({
  validateSearch: searchSchema,
  component: VariablesPage,
})

const SKELETON_ROWS = 3
const COLUMNS = 7
/** Group filter value: every group. */
const ALL_GROUPS = "all"

/**
 * Workspace variables (docs/api/variables.md): configuration that is not secret. The list is small and not paged: one row
 * per variable (a name may exist in several groups) with its value. Filter by group; "Groups" manages them.
 */
function VariablesPage() {
  const workspaceId = useWorkspaceId()
  const { data, isLoading, error } = useGetVariableList(workspaceId)
  const remove = useDeleteVariable(workspaceId)
  const [creating, setCreating] = useState(false)
  const [editing, setEditing] = useState<WorkspaceVariable | null>(null)
  const [deleting, setDeleting] = useState<WorkspaceVariable | null>(null)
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
  const variables = (data ?? []).filter(
    (s) => groupFilter === ALL_GROUPS || s.groupId === groupFilter
  )

  return (
    <ListPage>
      <PageHeader
        divider={false}
        title="Variables"
        meta={<PageCount>{data ? `${data.length} variables` : "…"}</PageCount>}
        description={
          <>
            Configuration applications reference as{" "}
            <code className="font-mono">{variableReference("NAME")}</code>. Not encrypted: everyone
            in the workspace sees the values. Passwords and keys belong in Secrets.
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
              New variable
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
              <TableHead className="px-4">Value</TableHead>
              <TableHead className="px-4">Description</TableHead>
              <TableHead className="px-4">Updated</TableHead>
              <TableHead className="px-4">Used by</TableHead>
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
            ) : variables.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={COLUMNS} className="py-12 text-center text-muted-foreground">
                  <div className="mx-auto max-w-xs space-y-3 whitespace-normal">
                    <div className="mx-auto flex size-10 items-center justify-center rounded-full bg-muted">
                      <Variable className="size-5" />
                    </div>
                    <p className="text-sm font-semibold text-foreground">
                      {groupFilter === ALL_GROUPS
                        ? "No variables yet"
                        : "No variables in this group"}
                    </p>
                    <p className="text-xs">
                      Add a URL, host name or flag, then reference it from an application's values,
                      manifests or compose file.
                    </p>
                  </div>
                </TableCell>
              </TableRow>
            ) : (
              variables.map((variable) => {
                const behind = variable.usedBy.filter(
                  (u) => u.appliedValue !== null && u.appliedValue !== variable.value
                ).length
                return (
                  <TableRow key={variable.id}>
                    <TableCell className="px-4 py-3 font-mono font-semibold">
                      {variable.name}
                    </TableCell>
                    <TableCell className="px-4 font-mono text-subtle-foreground">
                      {variable.groupName}
                    </TableCell>
                    <TableCell className="px-4">
                      <VariableValue name={variable.name} value={variable.value} />
                    </TableCell>
                    <TableCell className="max-w-48 truncate px-4 text-subtle-foreground">
                      {variable.description ?? "—"}
                    </TableCell>
                    <TableCell className="px-4 text-muted-foreground">
                      {formatAgo(variable.updatedAt ?? variable.createdAt)} by{" "}
                      {variable.updatedBy ?? variable.createdBy}
                    </TableCell>
                    <TableCell className="px-4">
                      {variable.usedBy.length === 0 ? (
                        <span className="text-muted-foreground">—</span>
                      ) : (
                        <div className="flex flex-wrap items-center gap-1.5">
                          {variable.usedBy.map((u) => (
                            <VariableUsageName key={u.appId} usage={u} link />
                          ))}
                          {behind > 0 && <ToneBadge tone="warning">{behind} need apply</ToneBadge>}
                        </div>
                      )}
                    </TableCell>
                    <TableCell className="px-4 text-right">
                      <div className="flex justify-end gap-1">
                        <IconButton
                          icon="edit"
                          label={`Edit ${variable.name}`}
                          onClick={() => setEditing(variable)}
                        />
                        <IconButton
                          icon="delete"
                          label={`Delete ${variable.name}`}
                          tone="danger"
                          disabled={variable.usedBy.length > 0}
                          title={
                            variable.usedBy.length > 0
                              ? `Used by ${variable.usedBy.map((u) => u.appName).join(", ")}: remove the references first.`
                              : undefined
                          }
                          onClick={() => setDeleting(variable)}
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

      <CreateVariableDialog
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
      <EditVariableDialog
        variable={editing}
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
              toast.success(`Variable ${deleting.name} deleted`)
              setDeleting(null)
            },
          })
        }
      />
    </ListPage>
  )
}

/** One line, cut when long (the tooltip and the copy button have all of it); React renders it as text. */
function VariableValue({ name, value }: { name: string; value: string }) {
  const { copied, copy } = useCopy()
  return (
    <div className="flex max-w-56 items-center gap-1">
      <span className="truncate font-mono text-xs" title={value}>
        {value}
      </span>
      <IconButton
        icon={copied ? "copied" : "copy"}
        label={`Copy value of ${name}`}
        onClick={() => void copy(value)}
      />
    </div>
  )
}
