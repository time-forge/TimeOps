import { useState } from "react"
import { createFileRoute } from "@tanstack/react-router"
import { Plus, SquareStack } from "lucide-react"
import { toast } from "sonner"

import type { Environment } from "@/@types/models"
import { EnvironmentBadge } from "@/components/environments/environment-badge"
import { EnvironmentDialog } from "@/components/environments/environment-dialog"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { DataListCard, ListPage } from "@/components/shared/data-list"
import { IconButton } from "@/components/shared/icon-button"
import { Icon } from "@/components/shared/icons"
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
import {
  useDeleteEnvironment,
  useGetEnvironmentList,
  useReorderEnvironments,
} from "@/hooks/api/use-environment"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { STICKY_HEADER } from "@/lib/data-list"
import { RULE_MODES } from "@/lib/environment"

export const Route = createFileRoute("/_app/environments/")({
  component: EnvironmentsPage,
})

const SKELETON_ROWS = 3
const COLUMNS = 5

const ruleLabel = (rule: Environment["rules"][number]) =>
  `${RULE_MODES.find((m) => m.value === rule.mode)?.label ?? rule.mode}: ${rule.clusterName ?? "any cluster"} / ${rule.namespacePattern}`

/**
 * Environments of the workspace (docs/api/environments.md), in promotion order: move rows up and down. Small list, not
 * paged. Deleting one keeps its applications (they lose the label).
 */
function EnvironmentsPage() {
  const workspaceId = useWorkspaceId()
  const { data, isLoading, error } = useGetEnvironmentList(workspaceId)
  const remove = useDeleteEnvironment(workspaceId)
  const reorder = useReorderEnvironments(workspaceId)
  const [dialog, setDialog] = useState<{ environment: Environment | null } | null>(null)
  const [deleting, setDeleting] = useState<Environment | null>(null)
  const environments = data ?? []

  const move = (index: number, by: -1 | 1) => {
    const ids = environments.map((e) => e.id)
    ;[ids[index], ids[index + by]] = [ids[index + by], ids[index]]
    reorder.mutate(ids)
  }

  return (
    <ListPage>
      <div className="flex shrink-0 flex-col justify-between gap-3 border-b pb-3 sm:flex-row sm:items-center">
        <div>
          <div className="flex items-center gap-2.5">
            <h1 className="text-xl font-bold tracking-tight">Environments</h1>
            <span className="rounded-full border bg-muted px-2 py-0.5 font-mono text-[11px] text-muted-foreground">
              {data ? `${data.length} environments` : "…"}
            </span>
          </div>
          <p className="mt-1 text-xs text-muted-foreground">
            Stages applications belong to, in promotion order. Protected ones ask for their name
            before apply and uninstall.
          </p>
        </div>
        <Button onClick={() => setDialog({ environment: null })}>
          <Plus data-icon="inline-start" />
          New environment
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
              <TableHead className="px-4">Environment</TableHead>
              <TableHead className="px-4">Rules</TableHead>
              <TableHead className="px-4">Applications</TableHead>
              <TableHead className="px-4">Order</TableHead>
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
            ) : environments.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={COLUMNS} className="py-12 text-center text-muted-foreground">
                  <div className="mx-auto max-w-xs space-y-3 whitespace-normal">
                    <div className="mx-auto flex size-10 items-center justify-center rounded-full bg-muted">
                      <SquareStack className="size-5" />
                    </div>
                    <p className="text-sm font-semibold text-foreground">No environments yet</p>
                    <p className="text-xs">
                      Create dev, staging and production (or any names), then pick one on each
                      application.
                    </p>
                  </div>
                </TableCell>
              </TableRow>
            ) : (
              environments.map((environment, index) => (
                <TableRow key={environment.id}>
                  <TableCell className="px-4 py-3">
                    <EnvironmentBadge environment={environment} />
                    {environment.description && (
                      <div className="mt-1 max-w-72 truncate text-muted-foreground">
                        {environment.description}
                      </div>
                    )}
                  </TableCell>
                  <TableCell className="max-w-80 px-4">
                    {environment.rules.length === 0 ? (
                      <span className="text-muted-foreground">None</span>
                    ) : (
                      <div
                        className="truncate font-mono text-muted-foreground"
                        title={environment.rules.map(ruleLabel).join("\n")}
                      >
                        {environment.rules.map(ruleLabel).join(" · ")}
                      </div>
                    )}
                  </TableCell>
                  <TableCell className="px-4">
                    <div className="flex items-center gap-1.5">
                      <span className="font-mono">{environment.applicationCount}</span>
                      {environment.violations > 0 && (
                        <span title="Applications placed where an 'Only' rule now refuses them (saved before the rule). Edit them to fix.">
                          <ToneBadge tone="warning">
                            <Icon name="warning" className="size-3" />
                            {environment.violations} outside its rules
                          </ToneBadge>
                        </span>
                      )}
                    </div>
                  </TableCell>
                  <TableCell className="px-4">
                    <div className="flex gap-1">
                      <IconButton
                        icon="moveUp"
                        label={`Move ${environment.name} up`}
                        disabled={index === 0 || reorder.isPending}
                        onClick={() => move(index, -1)}
                      />
                      <IconButton
                        icon="moveDown"
                        label={`Move ${environment.name} down`}
                        disabled={index === environments.length - 1 || reorder.isPending}
                        onClick={() => move(index, 1)}
                      />
                    </div>
                  </TableCell>
                  <TableCell className="px-4 text-right">
                    <div className="flex justify-end gap-1">
                      <IconButton
                        icon="edit"
                        label={`Edit ${environment.name}`}
                        onClick={() => setDialog({ environment })}
                      />
                      <IconButton
                        icon="delete"
                        label={`Delete ${environment.name}`}
                        tone="danger"
                        onClick={() => setDeleting(environment)}
                      />
                    </div>
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </DataListCard>

      {dialog && (
        <EnvironmentDialog
          key={dialog.environment?.id ?? "new"}
          open
          environment={dialog.environment}
          onOpenChange={(open) => !open && setDialog(null)}
          workspaceId={workspaceId}
        />
      )}
      <ConfirmDialog
        open={deleting !== null}
        onOpenChange={(open) => !open && setDeleting(null)}
        destructive
        title={`Delete ${deleting?.name ?? ""}`}
        description={
          deleting && deleting.applicationCount > 0
            ? `${deleting.applicationCount} application(s) keep running and lose this environment. Their rules and protection no longer apply.`
            : "No application uses it."
        }
        confirmLabel="Delete"
        pendingLabel="Deleting…"
        confirmText={deleting?.name}
        isPending={remove.isPending}
        onConfirm={() =>
          deleting &&
          remove.mutate(deleting.id, {
            onSuccess: () => {
              toast.success(`Environment ${deleting.name} deleted`)
              setDeleting(null)
            },
          })
        }
      />
    </ListPage>
  )
}
