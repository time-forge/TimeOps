import { useState } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { ArrowLeft, Eye, Play, Trash2, Undo2 } from "lucide-react"
import { toast } from "sonner"

import type { AppRunMode } from "@/@types/models"
import { AppForm } from "@/components/apps/app-form"
import { appFormDefaults, toSourceRequest } from "@/lib/app-form"
import { RunModeBadge } from "@/components/apps/app-run-badges"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { RunStatusBadge, ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import {
  useDeleteApp,
  useGetAppById,
  useGetAppRunList,
  useStartAppRun,
  useUpdateApp,
} from "@/hooks/api/use-app"
import { useGetClusterList } from "@/hooks/api/use-cluster"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { formatAgo, formatDuration } from "@/lib/format"

export const Route = createFileRoute("/_app/applications/$appId")({
  component: ApplicationPage,
})

const RUN_HISTORY = 20

function ApplicationPage() {
  const { appId } = Route.useParams()
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const { data: app, isLoading } = useGetAppById(workspaceId, appId)
  const { data: clusters } = useGetClusterList(workspaceId)
  const runs = useGetAppRunList(workspaceId, { appId, pageSize: RUN_HISTORY })
  const update = useUpdateApp(workspaceId, { meta: { skipErrorToast: true } })
  const start = useStartAppRun(workspaceId)
  const remove = useDeleteApp(workspaceId)
  const [confirm, setConfirm] = useState<"uninstall" | "delete" | "forget" | null>(null)

  if (isLoading || !workspaceId)
    return <div className="p-6 text-xs text-muted-foreground">Loading application…</div>
  if (!app) {
    return (
      <div className="space-y-3 p-6">
        <p className="text-sm font-semibold">Application not found</p>
        <Button variant="outline" render={<Link to="/applications" />}>
          <ArrowLeft data-icon="inline-start" />
          Back to applications
        </Button>
      </div>
    )
  }

  const deployed = app.inventoryCount > 0
  const run = (mode: AppRunMode) =>
    start.mutate(
      { appId, request: { mode, fromRunId: null } },
      {
        onSuccess: (next) => {
          setConfirm(null)
          void navigate({ to: "/application-runs/$runId", params: { runId: next.id } })
        },
      }
    )

  return (
    <div className="mx-auto max-w-6xl space-y-4 p-6">
      <div className="flex flex-col justify-between gap-3 border-b pb-4 sm:flex-row sm:items-center">
        <div className="space-y-1.5">
          <Link
            to="/applications"
            className="flex items-center gap-1.5 text-xs text-muted-foreground hover:text-foreground"
          >
            <ArrowLeft className="size-3.5" />
            Applications
          </Link>
          <div className="flex flex-wrap items-center gap-2.5">
            <h1 className="text-xl font-bold tracking-tight">{app.name}</h1>
            <ToneBadge tone={app.revision > 0 ? "success" : "muted"}>rev {app.revision}</ToneBadge>
            <ToneBadge tone="muted">{app.inventoryCount} objects</ToneBadge>
          </div>
          <p className="text-xs text-muted-foreground">
            <Link
              to="/clusters/$clusterId"
              params={{ clusterId: app.clusterId }}
              className="hover:underline"
            >
              {app.clusterName ?? app.clusterId}
            </Link>{" "}
            · namespace <span className="font-mono">{app.namespace}</span>
            {app.lastAppliedAt && ` · applied ${formatAgo(app.lastAppliedAt)}`}
          </p>
        </div>
        <div className="flex flex-wrap gap-2">
          <Button
            variant="outline"
            disabled={start.isPending || app.sourceUnreadable}
            onClick={() => run("plan")}
          >
            <Eye data-icon="inline-start" />
            Plan
          </Button>
          <Button disabled={start.isPending || app.sourceUnreadable} onClick={() => run("apply")}>
            <Play data-icon="inline-start" />
            Apply
          </Button>
          {deployed && (
            <Button
              variant="outline"
              disabled={start.isPending}
              onClick={() => setConfirm("uninstall")}
            >
              <Undo2 data-icon="inline-start" />
              Uninstall
            </Button>
          )}
          <Button variant="ghost" onClick={() => setConfirm(deployed ? "forget" : "delete")}>
            <Trash2 data-icon="inline-start" />
            {deployed ? "Forget" : "Delete"}
          </Button>
        </div>
      </div>

      {app.sourceUnreadable && (
        <div
          role="alert"
          className="rounded-lg border border-warning/30 bg-warning/10 p-3 text-xs text-warning"
        >
          The stored {app.sourceType === "yaml" ? "YAML" : "values"} could not be decrypted (the
          encryption keys of this installation changed). Paste the source again and save before
          planning or applying. Uninstall and delete still work.
        </div>
      )}

      {app.secretsChanged && (
        <div
          role="status"
          className="flex flex-col gap-2 rounded-lg border border-warning/30 bg-warning/10 p-3 text-xs text-warning sm:flex-row sm:items-center sm:justify-between"
        >
          <span>
            Secrets changed since the last apply: the cluster still runs the previous values of{" "}
            <span className="font-mono">{app.secretRefs.join(", ")}</span>. Apply to update.
          </span>
          <Button
            size="sm"
            variant="outline"
            disabled={start.isPending || app.sourceUnreadable}
            onClick={() => run("apply")}
          >
            <Play data-icon="inline-start" />
            Apply
          </Button>
        </div>
      )}

      <div className="grid gap-4 xl:grid-cols-[1fr_24rem]">
        <Card>
          <CardHeader>
            <CardTitle>Source</CardTitle>
          </CardHeader>
          <CardContent>
            <AppForm
              key={`${app.id}:${app.updatedAt ?? app.createdAt}`}
              initial={appFormDefaults(app)}
              clusters={clusters ?? []}
              editing
              isPending={update.isPending}
              submitLabel="Save"
              onSave={async (values) => {
                await update.mutateAsync({ appId, request: toSourceRequest(values) })
                toast.success("Saved. Changes deploy on the next apply.")
              }}
            />
          </CardContent>
        </Card>

        <Card>
          <CardHeader>
            <CardTitle>Runs</CardTitle>
          </CardHeader>
          <CardContent className="p-0">
            <Table className="text-xs">
              <TableHeader>
                <TableRow>
                  <TableHead className="px-4">Run</TableHead>
                  <TableHead className="px-4">Status</TableHead>
                  <TableHead className="px-4 text-right">When</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {runs.data?.items.length === 0 && (
                  <TableRow className="hover:bg-transparent">
                    <TableCell colSpan={3} className="px-4 py-6 text-center text-muted-foreground">
                      No runs yet. Plan to see what would change.
                    </TableCell>
                  </TableRow>
                )}
                {runs.data?.items.map((r) => (
                  <TableRow
                    key={r.id}
                    className="cursor-pointer"
                    onClick={() =>
                      void navigate({ to: "/application-runs/$runId", params: { runId: r.id } })
                    }
                  >
                    <TableCell className="px-4">
                      <div className="flex items-center gap-2">
                        <RunModeBadge mode={r.mode} />
                        <span className="font-mono text-muted-foreground">
                          {r.version ?? "yaml"}
                        </span>
                      </div>
                    </TableCell>
                    <TableCell className="px-4">
                      <RunStatusBadge status={r.status} />
                    </TableCell>
                    <TableCell className="px-4 text-right text-muted-foreground">
                      {formatAgo(r.queuedAt)}
                      {r.startedAt && ` · ${formatDuration(r.startedAt, r.finishedAt)}`}
                    </TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </CardContent>
        </Card>
      </div>

      <ConfirmDialog
        open={confirm === "uninstall"}
        onOpenChange={(next) => !next && setConfirm(null)}
        destructive
        title={`Uninstall ${app.name}`}
        description="Deletes every object TimeOps applied for this application, in reverse order. Namespaces and CRDs are kept."
        confirmLabel="Uninstall"
        pendingLabel="Starting…"
        confirmText={app.name}
        isPending={start.isPending}
        onConfirm={() => run("uninstall")}
      />
      <ConfirmDialog
        open={confirm === "delete" || confirm === "forget"}
        onOpenChange={(next) => !next && setConfirm(null)}
        destructive
        title={confirm === "forget" ? `Forget ${app.name}` : `Delete ${app.name}`}
        description={
          confirm === "forget"
            ? "Removes the application from TimeOps only. Its objects stay in the cluster, unmanaged. Run history stays."
            : "Nothing is deployed, so nothing in the cluster changes. Run history stays."
        }
        confirmLabel={confirm === "forget" ? "Forget" : "Delete"}
        pendingLabel="Deleting…"
        confirmText={app.name}
        isPending={remove.isPending}
        onConfirm={() =>
          remove.mutate(
            { appId, forget: confirm === "forget" },
            {
              onSuccess: () => {
                toast.success(`Application ${app.name} removed`)
                void navigate({ to: "/applications" })
              },
            }
          )
        }
      />
    </div>
  )
}
