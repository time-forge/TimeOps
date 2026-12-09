import { useState } from "react"
import { createFileRoute, useNavigate } from "@tanstack/react-router"

import { TemplateGallery, TemplateSearch } from "@/components/docker/template-gallery"
import { PageHeader } from "@/components/shared/page-header"
import { ALL_CATEGORIES } from "@/lib/docker-template"

export const Route = createFileRoute("/_app/docker-templates/")({
  component: DockerTemplatesPage,
})

/** Docker templates (docs/ui.md): the built-in templates as cards; Deploy opens the new Docker app form on one. */
function DockerTemplatesPage() {
  const navigate = useNavigate()
  const [search, setSearch] = useState("")
  const [category, setCategory] = useState(ALL_CATEGORIES)
  return (
    <div className="container mx-auto flex flex-col gap-5 px-6 pt-5 pb-6">
      {/* The page scrolls as usual; the title and the search stay at the top. */}
      <PageHeader
        sticky
        divider={false}
        title="Templates"
        description="Ready-made Docker apps: pick one and deploy it on a Docker host."
        toolbar={
          <TemplateSearch
            search={search}
            onSearchChange={setSearch}
            category={category}
            onCategoryChange={setCategory}
          />
        }
      />
      <TemplateGallery
        search={search}
        category={category}
        actionLabel="Deploy"
        onPick={(template) =>
          void navigate({ to: "/docker-apps/new", search: { template: template.name } })
        }
      />
    </div>
  )
}
