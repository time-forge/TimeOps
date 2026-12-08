import { createFileRoute, useNavigate } from "@tanstack/react-router"

import { TemplateGallery } from "@/components/docker/template-gallery"
import { PageHeader } from "@/components/shared/page-header"

export const Route = createFileRoute("/_app/docker-templates/")({
  component: DockerTemplatesPage,
})

/** Docker templates (docs/ui.md): the built-in templates as cards; Deploy opens the new Docker app form on one. */
function DockerTemplatesPage() {
  const navigate = useNavigate()
  return (
    <div className="container mx-auto flex flex-col gap-5 px-6 pt-5 pb-6">
      <PageHeader
        title="Templates"
        description="Ready-made Docker apps: pick one and deploy it on a Docker host."
      />
      <TemplateGallery
        actionLabel="Deploy"
        onPick={(template) =>
          void navigate({ to: "/docker-apps/new", search: { template: template.name } })
        }
      />
    </div>
  )
}
