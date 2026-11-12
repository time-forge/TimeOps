import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { ArrowLeft } from "lucide-react"
import { z } from "zod"

import { AppForm } from "@/components/apps/app-form"
import { appFormDefaults, toSourceRequest } from "@/lib/app-form"
import { useCreateApp } from "@/hooks/api/use-app"
import { useGetClusterList } from "@/hooks/api/use-cluster"
import { useWorkspaceId } from "@/hooks/use-workspace-id"

const searchSchema = z.object({ clusterId: z.string().optional().catch(undefined) })

export const Route = createFileRoute("/_app/applications/new")({
  validateSearch: searchSchema,
  component: NewApplicationPage,
})

function NewApplicationPage() {
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const { clusterId } = Route.useSearch()
  const { data: clusters } = useGetClusterList(workspaceId)
  const create = useCreateApp(workspaceId, { meta: { skipErrorToast: true } })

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
        <h1 className="text-xl font-bold tracking-tight">New application</h1>
        <p className="text-xs text-muted-foreground">
          A Helm chart or plain YAML installed into one namespace of a cluster. Nothing is deployed
          until you plan and apply it.
        </p>
      </div>
      {clusters && (
        <AppForm
          initial={appFormDefaults(undefined, clusterId, workspaceId)}
          clusters={clusters}
          editing={false}
          isPending={create.isPending}
          submitLabel="Create application"
          onSave={async (values) => {
            const app = await create.mutateAsync({
              clusterId: values.clusterId,
              name: values.name,
              namespace: values.namespace,
              ...toSourceRequest(values),
            })
            await navigate({ to: "/applications/$appId", params: { appId: app.id } })
          }}
        />
      )}
    </div>
  )
}
