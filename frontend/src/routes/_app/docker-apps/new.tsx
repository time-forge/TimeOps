import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { ArrowLeft } from "lucide-react"
import { z } from "zod"

import { DockerAppForm } from "@/components/docker/docker-app-form"
import { Button } from "@/components/ui/button"
import {
  useCreateDockerApp,
  useGetDockerHostList,
  useStartDockerAppRun,
} from "@/hooks/api/use-docker"
import { useWorkspaceId } from "@/hooks/use-workspace-id"

const searchSchema = z.object({
  dockerHostId: z.string().optional().catch(undefined),
})

export const Route = createFileRoute("/_app/docker-apps/new")({
  validateSearch: searchSchema,
  component: NewDockerAppPage,
})

function NewDockerAppPage() {
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const { dockerHostId } = Route.useSearch()
  const { data: hosts } = useGetDockerHostList(workspaceId)
  const create = useCreateDockerApp(workspaceId, { meta: { skipErrorToast: true } })
  // A failed plan start toasts (the app exists by then; its page offers Plan again).
  const start = useStartDockerAppRun(workspaceId)
  const initialHost = dockerHostId ?? (hosts?.length === 1 ? hosts[0].id : undefined)

  return (
    <div className="mx-auto max-w-5xl space-y-4 p-6">
      <div className="space-y-1.5 border-b pb-4">
        <Link
          to="/docker-apps"
          className="flex items-center gap-1.5 text-xs text-muted-foreground hover:text-foreground"
        >
          <ArrowLeft className="size-3.5" />
          Docker apps
        </Link>
        <h1 className="text-page-title">New Docker app</h1>
        <p className="text-xs text-muted-foreground">
          A Docker Compose project on one Docker host. Nothing is deployed until you plan and apply
          it.
        </p>
      </div>
      {hosts && hosts.length === 0 && (
        <div className="space-y-3 rounded-lg border p-4 text-xs text-muted-foreground">
          <p>Add a Docker host first: a server with Docker installed.</p>
          <Button variant="outline" render={<Link to="/docker-hosts" />}>
            Docker hosts
          </Button>
        </div>
      )}
      {hosts && hosts.length > 0 && (
        <DockerAppForm
          hosts={hosts}
          initialHostId={initialHost}
          isPending={create.isPending || start.isPending}
          onSave={async (values, plan) => {
            const app = await create.mutateAsync({
              dockerHostId: values.dockerHostId,
              name: values.name,
              compose: values.compose,
              timeoutSeconds: values.timeoutSeconds,
              secretGroupIds: values.secretGroupIds,
            })
            if (plan) {
              try {
                const run = await start.mutateAsync({
                  appId: app.id,
                  request: { mode: "plan", fromRunId: null },
                })
                await navigate({ to: "/docker-app-runs/$runId", params: { runId: run.id } })
                return
              } catch {
                // Toasted by the global handler; the app page still offers Plan.
              }
            }
            await navigate({ to: "/docker-apps/$appId", params: { appId: app.id } })
          }}
        />
      )}
    </div>
  )
}
