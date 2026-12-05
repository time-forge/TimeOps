import { useState } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { ArrowLeft } from "lucide-react"
import { z } from "zod"

import { DockerAppForm } from "@/components/docker/docker-app-form"
import { DockerTemplateForm } from "@/components/docker/docker-template-form"
import { Button } from "@/components/ui/button"
import { Tabs, TabsList, TabsTrigger } from "@/components/ui/tabs"
import {
  useCreateDockerApp,
  useGetDockerHostList,
  useGetDockerTemplateList,
  useStartDockerAppRun,
} from "@/hooks/api/use-docker"
import { useWorkspaceId } from "@/hooks/use-workspace-id"

const searchSchema = z.object({
  dockerHostId: z.string().optional().catch(undefined),
})

type Source = "compose" | "template"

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
  const { data: templates } = useGetDockerTemplateList(workspaceId)
  const [source, setSource] = useState<Source>("compose")
  const initialHost = dockerHostId ?? (hosts?.length === 1 ? hosts[0].id : undefined)

  /** After creating: plan right away (its run page) or open the app. */
  const created = async (appId: string, plan: boolean) => {
    if (plan) {
      try {
        const run = await start.mutateAsync({ appId, request: { mode: "plan", fromRunId: null } })
        await navigate({ to: "/docker-app-runs/$runId", params: { runId: run.id } })
        return
      } catch {
        // Toasted by the global handler; the app page still offers Plan.
      }
    }
    await navigate({ to: "/docker-apps/$appId", params: { appId } })
  }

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
        <Tabs value={source} onValueChange={(next) => setSource(next as Source)}>
          <TabsList>
            <TabsTrigger value="compose" className="text-xs">
              Compose
            </TabsTrigger>
            <TabsTrigger value="template" className="text-xs">
              Template
            </TabsTrigger>
          </TabsList>
        </Tabs>
      )}
      {hosts && hosts.length > 0 && source === "compose" && (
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
            await created(app.id, plan)
          }}
        />
      )}
      {hosts && hosts.length > 0 && source === "template" && templates && (
        <DockerTemplateForm
          hosts={hosts}
          templates={templates}
          initialHostId={initialHost}
          isPending={create.isPending || start.isPending}
          onSave={async (values, plan) => {
            const app = await create.mutateAsync({
              dockerHostId: values.dockerHostId,
              name: values.name,
              compose: null,
              timeoutSeconds: null,
              secretGroupIds: values.secretGroupIds,
              template: values.template,
              inputs: values.inputs,
              secretInputs: values.secretInputs,
            })
            await created(app.id, plan)
          }}
        />
      )}
    </div>
  )
}
