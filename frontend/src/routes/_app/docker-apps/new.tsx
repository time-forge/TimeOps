import { useState } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { Code2, Layers, type LucideIcon } from "lucide-react"

import { Icon } from "@/components/shared/icons"
import { z } from "zod"

import { DockerAppForm } from "@/components/docker/docker-app-form"
import { DockerTemplateForm } from "@/components/docker/docker-template-form"
import { Button } from "@/components/ui/button"
import {
  useCreateDockerApp,
  useGetDockerHostList,
  useGetDockerTemplateList,
  useStartDockerAppRun,
} from "@/hooks/api/use-docker"
import { useCreateAndRun } from "@/hooks/use-create-and-run"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { cn } from "@/lib/utils"

const searchSchema = z.object({
  dockerHostId: z.string().optional().catch(undefined),
  /** A template to open the form on (the template catalog's Deploy). */
  template: z.string().optional().catch(undefined),
})

type Source = "compose" | "template"

const SOURCES: { value: Source; title: string; description: string; icon: LucideIcon }[] = [
  {
    value: "template",
    title: "From a template",
    description: "A ready-made app with a form and checked inputs",
    icon: Layers,
  },
  {
    value: "compose",
    title: "Compose file",
    description: "Your own docker-compose.yml, with secret references",
    icon: Code2,
  },
]

export const Route = createFileRoute("/_app/docker-apps/new")({
  validateSearch: searchSchema,
  component: NewDockerAppPage,
})

function NewDockerAppPage() {
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const { dockerHostId, template } = Route.useSearch()
  const { data: hosts } = useGetDockerHostList(workspaceId)
  const create = useCreateDockerApp(workspaceId, { meta: { skipErrorToast: true } })
  // A failed run start toasts (the app exists by then; its page offers Plan and Apply again).
  const start = useStartDockerAppRun(workspaceId)
  const { data: templates } = useGetDockerTemplateList(workspaceId)
  const [source, setSource] = useState<Source>("template")
  const initialHost = dockerHostId ?? (hosts?.length === 1 ? hosts[0].id : undefined)

  /** Create, then nothing, a plan or an apply (hooks/use-create-and-run.tsx). */
  const { submit, confirmDialog } = useCreateAndRun({
    workspaceId,
    startRun: (appId, request) => start.mutateAsync({ appId, request }),
    openRun: (runId) => navigate({ to: "/docker-app-runs/$runId", params: { runId } }),
    openApp: (appId) => navigate({ to: "/docker-apps/$appId", params: { appId } }),
  })

  return (
    <div className="mx-auto max-w-3xl space-y-6 p-6">
      <div className="space-y-1.5 border-b pb-4">
        <Link
          to="/docker-apps"
          className="flex items-center gap-1.5 text-xs text-muted-foreground hover:text-foreground"
        >
          <Icon name="back" className="size-3.5" />
          Docker apps
        </Link>
        <h1 className="text-page-title">New Docker app</h1>
        <p className="text-xs text-muted-foreground">
          A Docker Compose project on one Docker host. Create & apply deploys it at once; a draft
          deploys nothing until you apply it.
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
        <div className="space-y-2">
          <p className="text-xs font-semibold">Configuration source</p>
          <div
            className="grid gap-3 sm:grid-cols-2"
            role="radiogroup"
            aria-label="Configuration source"
          >
            {SOURCES.map((s) => {
              const selected = s.value === source
              const SourceIcon = s.icon
              return (
                <Button
                  key={s.value}
                  type="button"
                  role="radio"
                  aria-checked={selected}
                  variant="outline"
                  className={cn(
                    "h-auto! items-start justify-start gap-3 p-3.5 text-left whitespace-normal",
                    // The chosen source: primary border + ring, set for both themes (the outline variant
                    // has its own dark border and background) and kept on hover.
                    selected &&
                      "border-primary bg-primary-soft ring-1 ring-primary hover:bg-primary-soft dark:border-primary dark:bg-primary-soft dark:hover:bg-primary-soft"
                  )}
                  onClick={() => setSource(s.value)}
                >
                  <SourceIcon
                    className={
                      selected ? "mt-0.5 text-primary-text" : "mt-0.5 text-muted-foreground"
                    }
                  />
                  <span>
                    <span className="block text-sm font-medium">{s.title}</span>
                    <span className="mt-0.5 block text-xs font-normal text-muted-foreground">
                      {s.description}
                    </span>
                  </span>
                </Button>
              )
            })}
          </div>
        </div>
      )}
      {hosts && hosts.length > 0 && source === "compose" && (
        <DockerAppForm
          hosts={hosts}
          initialHostId={initialHost}
          isPending={create.isPending || start.isPending}
          onSave={(values, action) =>
            submit(action, values.environmentId || null, () =>
              create.mutateAsync({
                dockerHostId: values.dockerHostId,
                name: values.name,
                compose: values.compose,
                timeoutSeconds: values.timeoutSeconds,
                variableGroupIds: values.variableGroupIds,
                environmentId: values.environmentId || null,
              })
            )
          }
        />
      )}
      {hosts && hosts.length > 0 && source === "template" && templates && (
        <DockerTemplateForm
          hosts={hosts}
          templates={templates}
          initialHostId={initialHost}
          initialTemplate={template}
          isPending={create.isPending || start.isPending}
          onSave={(values, action) =>
            submit(action, values.environmentId, () =>
              create.mutateAsync({
                dockerHostId: values.dockerHostId,
                name: values.name,
                compose: null,
                timeoutSeconds: null,
                variableGroupIds: values.variableGroupIds,
                template: values.template,
                inputs: values.inputs,
                secretInputs: values.secretInputs,
                limits: values.limits,
                environmentId: values.environmentId,
              })
            )
          }
        />
      )}
      {confirmDialog}
    </div>
  )
}
