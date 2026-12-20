import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { ArrowLeft } from "lucide-react"
import { z } from "zod"

import { AppForm } from "@/components/apps/app-form"
import { appFormDefaults, suggestName, toSourceRequest } from "@/lib/app-form"
import { useCreateApp, useStartAppRun } from "@/hooks/api/use-app"
import { useGetClusterList } from "@/hooks/api/use-cluster"
import { useCreateAndRun } from "@/hooks/use-create-and-run"
import { useWorkspaceId } from "@/hooks/use-workspace-id"

/** `repoUrl` + `chart` (+ `version`) come from the Charts page's "Create application". */
const searchSchema = z.object({
  clusterId: z.string().optional().catch(undefined),
  repoUrl: z.string().optional().catch(undefined),
  chart: z.string().optional().catch(undefined),
  version: z.string().optional().catch(undefined),
})

export const Route = createFileRoute("/_app/applications/new")({
  validateSearch: searchSchema,
  component: NewApplicationPage,
})

function NewApplicationPage() {
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const { clusterId, repoUrl, chart, version } = Route.useSearch()
  const { data: clusters } = useGetClusterList(workspaceId)
  const create = useCreateApp(workspaceId, { meta: { skipErrorToast: true } })
  // A failed run start toasts (the application exists by then; its page offers Plan and Apply again).
  const start = useStartAppRun(workspaceId)
  /** Create, then nothing, a plan or an apply (hooks/use-create-and-run.tsx). */
  const { submit, confirmDialog } = useCreateAndRun({
    workspaceId,
    startRun: (appId, request) => start.mutateAsync({ appId, request }),
    openRun: (runId) => navigate({ to: "/application-runs/$runId", params: { runId } }),
    openApp: (appId) => navigate({ to: "/applications/$appId", params: { appId } }),
  })
  // Only one cluster: nothing to choose.
  const initialCluster = clusterId ?? (clusters?.length === 1 ? clusters[0].id : undefined)

  return (
    <div className="mx-auto max-w-5xl space-y-4 p-6">
      <div className="space-y-1.5 border-b pb-4">
        <Link
          to="/applications"
          className="flex items-center gap-1.5 text-xs text-muted-foreground hover:text-foreground"
        >
          <ArrowLeft className="size-3.5" />
          Applications
        </Link>
        <h1 className="text-page-title">New application</h1>
        <p className="text-xs text-muted-foreground">
          A Helm chart or plain YAML installed into one namespace of a cluster. Create & apply
          installs it at once; a draft deploys nothing until you apply it.
        </p>
      </div>
      {clusters && (
        <AppForm
          initial={{
            ...appFormDefaults(undefined, initialCluster, workspaceId),
            ...(repoUrl && chart
              ? {
                  sourceType: "helm_repo" as const,
                  repoUrl,
                  chart,
                  version: version ?? "",
                  name: suggestName(chart, repoUrl) ?? "",
                }
              : {}),
          }}
          clusters={clusters}
          editing={false}
          isPending={create.isPending || start.isPending}
          onSave={(values, action) =>
            submit(action ?? "plan", values.environmentId || null, () =>
              create.mutateAsync({
                clusterId: values.clusterId,
                name: values.name,
                namespace: values.namespace,
                ...toSourceRequest(values),
              })
            )
          }
        />
      )}
      {confirmDialog}
    </div>
  )
}
