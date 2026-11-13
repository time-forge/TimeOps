import { Info } from "lucide-react"
import { toast } from "sonner"

import type { App } from "@/@types/models"
import { AppForm } from "@/components/apps/app-form"
import { IconButton } from "@/components/shared/icon-button"
import { Sheet, SheetContent, SheetDescription, SheetTitle } from "@/components/ui/sheet"
import { useGetClusterList } from "@/hooks/api/use-cluster"
import { useUpdateApp } from "@/hooks/api/use-app"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { appFormDefaults, toSourceRequest } from "@/lib/app-form"
import { sourceLabel } from "@/lib/app-tree"

const SOURCE_TYPE: Record<App["sourceType"], string> = {
  helm_repo: "Helm repository",
  oci: "OCI registry",
  yaml: "YAML",
  git: "Git repository",
}

/**
 * Application details and options (reference: Details modal), then the source form: edits are saved here and deploy
 * on the next Apply.
 */
export function AppDetailsSheet({
  app,
  open,
  onOpenChange,
}: {
  app: App
  open: boolean
  onOpenChange: (open: boolean) => void
}) {
  const workspaceId = useWorkspaceId()
  const { data: clusters } = useGetClusterList(workspaceId)
  const update = useUpdateApp(workspaceId, { meta: { skipErrorToast: true } })

  return (
    <Sheet open={open} onOpenChange={onOpenChange}>
      <SheetContent
        side="right"
        showCloseButton={false}
        className="w-full gap-0 data-[side=right]:w-full data-[side=right]:sm:max-w-4xl"
      >
        <div className="flex items-center gap-2 border-b px-4 py-3">
          <Info className="size-5 text-primary" />
          <div className="min-w-0 flex-1">
            <SheetTitle className="text-base">Application details</SheetTitle>
            <SheetDescription className="text-xs">
              Source, destination and options of {app.name}
            </SheetDescription>
          </div>
          <IconButton icon="close" label="Close" onClick={() => onOpenChange(false)} />
        </div>

        <div className="min-h-0 flex-1 space-y-5 overflow-y-auto p-4">
          <div className="grid grid-cols-1 gap-3 text-xs sm:grid-cols-2">
            <Field label="Source">{SOURCE_TYPE[app.sourceType]}</Field>
            <Field label="Chart / version" mono>
              {sourceLabel(app)}
            </Field>
            {app.git && (
              <Field label="Repository" mono>
                {app.git.repositoryUrl ?? "deleted repository"}
                {app.git.valueFiles.length > 0 && ` (values: ${app.git.valueFiles.join(", ")})`}
              </Field>
            )}
            {app.repoUrl && (
              <Field label="Repository" mono>
                {app.repoUrl}
              </Field>
            )}
            <Field label="Destination" mono>
              {app.clusterName ?? app.clusterId} ({app.namespace})
            </Field>
            <Field label="Secret groups" mono>
              {app.secretGroups.map((g) => g.name).join(" → ") || "—"}
            </Field>
            <Field label="Managed Secret" mono>
              {app.managedSecretName
                ? `${app.managedSecretName} (${app.managedSecretKeys.join(", ")})`
                : "—"}
            </Field>
          </div>
          <div className="space-y-2 rounded-xl border bg-muted/30 p-3.5 text-xs">
            <span className="block font-semibold text-muted-foreground">Sync options</span>
            <div className="flex flex-wrap gap-4 font-mono text-[11px]">
              <Flag label="AutoSync" value={false} />
              <Flag label="AdoptExisting" value={app.adoptExisting} />
              <Flag label="OverwriteSecrets" value={app.overwriteSecrets} />
              <Flag label="Prune" value />
              <span>
                HealthTimeout: <strong className="text-primary">{app.timeoutSeconds}s</strong>
              </span>
            </div>
          </div>

          <section className="space-y-3">
            <h3 className="text-sm font-semibold">Edit source</h3>
            <AppForm
              key={`${app.id}:${app.updatedAt ?? app.createdAt}`}
              initial={appFormDefaults(app)}
              clusters={clusters ?? []}
              editing
              isPending={update.isPending}
              submitLabel="Save"
              onSave={async (values) => {
                await update.mutateAsync({ appId: app.id, request: toSourceRequest(values) })
                toast.success("Saved. Changes deploy on the next apply.")
              }}
            />
          </section>
        </div>
      </SheetContent>
    </Sheet>
  )
}

function Field({
  label,
  mono = false,
  children,
}: {
  label: string
  mono?: boolean
  children: React.ReactNode
}) {
  return (
    <div className="space-y-1 rounded-xl border bg-muted/30 p-3.5">
      <span className="block font-semibold text-muted-foreground">{label}</span>
      <span className={mono ? "font-mono break-all" : undefined}>{children}</span>
    </div>
  )
}

function Flag({ label, value }: { label: string; value: boolean }) {
  return (
    <span>
      {label}:{" "}
      <strong className={value ? "text-success" : "text-muted-foreground"}>
        {value ? "true" : "false"}
      </strong>
    </span>
  )
}
