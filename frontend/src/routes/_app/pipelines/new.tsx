import { useState } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"

import { PipelineEditor } from "@/components/pipelines/pipeline-editor"
import { Icon } from "@/components/shared/icons"
import { Button } from "@/components/ui/button"
import { Spinner } from "@/components/ui/spinner"
import { useCreatePipeline } from "@/hooks/api/use-pipeline"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { PIPELINE_STARTER } from "@/lib/pipeline"

export const Route = createFileRoute("/_app/pipelines/new")({
  component: NewPipelinePage,
})

function NewPipelinePage() {
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const [yaml, setYaml] = useState(PIPELINE_STARTER)
  const create = useCreatePipeline(workspaceId, { meta: { skipErrorToast: true } })

  const save = () =>
    create.mutate(yaml, {
      onSuccess: ({ pipeline }) =>
        void navigate({ to: "/pipelines/$pipelineId", params: { pipelineId: pipeline.id } }),
    })

  return (
    <div className="flex h-full flex-col gap-4 p-6">
      <div className="flex flex-col justify-between gap-3 border-b pb-4 sm:flex-row sm:items-end">
        <div className="space-y-1.5">
          <Link
            to="/pipelines"
            className="flex items-center gap-1.5 text-xs text-muted-foreground hover:text-foreground"
          >
            <Icon name="back" className="size-3.5" />
            Pipelines
          </Link>
          <h1 className="text-page-title">New pipeline</h1>
        </div>
        <Button disabled={!workspaceId || !yaml.trim() || create.isPending} onClick={save}>
          {create.isPending && <Spinner data-icon="inline-start" />}
          Create pipeline
        </Button>
      </div>
      <PipelineEditor
        workspaceId={workspaceId}
        value={yaml}
        onChange={(next) => {
          setYaml(next)
          create.reset()
        }}
        saveError={create.error ? getErrorMessage(create.error) : null}
      />
    </div>
  )
}
