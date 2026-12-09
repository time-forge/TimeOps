import { useState } from "react"
import { Layers } from "lucide-react"

import type { DockerTemplate } from "@/@types/models"
import { TemplateLogo } from "@/components/docker/template-logo"
import { Icon } from "@/components/shared/icons"
import { LoadingSkeleton } from "@/components/shared/loading-skeleton"
import { EmptyState, QueryState } from "@/components/shared/query-state"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { Card, CardContent } from "@/components/ui/card"
import { InputGroup, InputGroupAddon, InputGroupInput } from "@/components/ui/input-group"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { useGetDockerTemplateList } from "@/hooks/api/use-docker"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import {
  ALL_CATEGORIES,
  categoryLabel,
  templateCategoryItems,
  VERSION_INPUT,
} from "@/lib/docker-template"
import { cn } from "@/lib/utils"

const versionsOf = (template: DockerTemplate) =>
  template.inputs.find((i) => i.name === VERSION_INPUT)?.options ?? []

type TemplateCardProps = {
  template: DockerTemplate
  selected: boolean
  actionLabel: string
  onSelect: (name: string) => void
  onPick: (template: DockerTemplate) => void
}

/** One template: logo, title, description, versions; the selected card shows the action on its edge. */
function TemplateCard({ template, selected, actionLabel, onSelect, onPick }: TemplateCardProps) {
  return (
    <div className="relative h-full">
      <Card
        role="button"
        tabIndex={0}
        aria-pressed={selected}
        onClick={() => onSelect(template.name)}
        onKeyDown={(e) => {
          if (e.key === "Enter" || e.key === " ") {
            e.preventDefault()
            onSelect(template.name)
          }
        }}
        className={cn(
          "h-full cursor-pointer transition-shadow outline-none hover:shadow-md focus-visible:ring-[3px] focus-visible:ring-ring/50",
          selected && "ring-primary"
        )}
      >
        <CardContent className="flex h-full flex-col gap-4">
          <div className="flex items-start gap-4">
            <div className="flex size-12 shrink-0 items-center justify-center">
              <TemplateLogo
                icon={template.icon}
                className="size-12"
                fallback={<Layers className="size-8 text-muted-foreground" />}
              />
            </div>
            <div className="min-w-0 flex-1">
              <div className="flex items-start justify-between gap-2">
                <h3 className="text-lg font-medium">{template.title}</h3>
                {template.category && (
                  <Badge variant="secondary" className="mt-1 text-muted-foreground">
                    {categoryLabel(template.category)}
                  </Badge>
                )}
              </div>
              <p className="mt-1 text-sm text-muted-foreground">{template.description}</p>
            </div>
          </div>
          <div className="mt-auto flex flex-wrap items-center gap-1.5 pb-2">
            {versionsOf(template).map((v) => (
              <Badge
                key={v}
                variant="outline"
                className="bg-muted font-mono font-normal text-muted-foreground"
              >
                {v}
              </Badge>
            ))}
          </div>
        </CardContent>
      </Card>

      {selected && (
        // A solid underlay: a button is translucent in the dark theme, so the card's border would
        // show through it.
        <div className="absolute right-4 -bottom-4 rounded-lg bg-card">
          <Button className="min-w-24" onClick={() => onPick(template)}>
            {actionLabel}
          </Button>
        </div>
      )}
    </div>
  )
}

/**
 * The Docker templates as cards (`GET /docker-templates`): search, category filter, a grid. Clicking a card selects it;
 * its action button (`actionLabel`: Deploy on the Templates page, Select in the picker dialog) calls `onPick`. The grid
 * scrolls on its own when the parent bounds the height (the picker dialog); toolbar stays put.
 */
export function TemplateGallery({
  actionLabel,
  onPick,
  selectedName: initialSelected,
  search: searchProp,
  category: categoryProp,
  className,
}: {
  actionLabel: string
  onPick: (template: DockerTemplate) => void
  /** The card selected first (e.g. the form's current template); the first one when unset. */
  selectedName?: string
  /**
   * Search and category from outside (a page that shows `TemplateSearch` in its sticky header); the gallery then shows
   * no search box of its own. Unset: the gallery keeps them and shows the box (the picker dialog).
   */
  search?: string
  category?: string
  className?: string
}) {
  const workspaceId = useWorkspaceId()
  const { data: templates, isLoading, error } = useGetDockerTemplateList(workspaceId)
  const [selectedName, setSelectedName] = useState<string | null>(initialSelected ?? null)
  const [ownSearch, setSearch] = useState("")
  const [ownCategory, setCategory] = useState<string>(ALL_CATEGORIES)
  const controlled = searchProp !== undefined
  const search = searchProp ?? ownSearch
  const category = categoryProp ?? ownCategory

  const list = templates ?? []
  const term = search.trim().toLowerCase()
  const filtered = list.filter(
    (t) =>
      (category === ALL_CATEGORIES || t.category === category) &&
      t.title.toLowerCase().includes(term)
  )
  const selected = selectedName ?? filtered.at(0)?.name ?? null

  return (
    <div className={cn("flex min-h-0 flex-col gap-6", className)}>
      {!controlled && (
        <TemplateSearch
          search={search}
          onSearchChange={setSearch}
          category={category}
          onCategoryChange={setCategory}
        />
      )}

      {/* The cards' own shape while loading; QueryState only for the error. */}
      {isLoading ? (
        <LoadingSkeleton type="grid" items={6} columns={3} className="gap-x-6 gap-y-8 pt-1" />
      ) : (
        <QueryState isLoading={false} error={error} />
      )}

      {templates &&
        (filtered.length === 0 ? (
          <EmptyState title="No results found" description="Try to change the search criteria" />
        ) : (
          // Padding inside the scroll area keeps the selected ring and the action button (below the
          // card's edge) from being clipped; the negative margin keeps the grid aligned.
          <div className="-mx-1 min-h-0 flex-1 overflow-y-auto px-1 pt-1 pb-6">
            <div className="grid grid-cols-1 gap-x-6 gap-y-8 md:grid-cols-2 lg:grid-cols-3">
              {filtered.map((t) => (
                <TemplateCard
                  key={t.name}
                  template={t}
                  selected={selected === t.name}
                  actionLabel={actionLabel}
                  onSelect={setSelectedName}
                  onPick={onPick}
                />
              ))}
            </div>
          </div>
        ))}
    </div>
  )
}

/**
 * The search box and category select of the template gallery: inside the gallery by default, or in a page's sticky
 * header (`PageHeader toolbar`) with the gallery given the same `search` and `category`.
 */
export function TemplateSearch({
  search,
  onSearchChange,
  category,
  onCategoryChange,
}: {
  search: string
  onSearchChange: (search: string) => void
  category: string
  onCategoryChange: (category: string) => void
}) {
  const workspaceId = useWorkspaceId()
  const { data: templates } = useGetDockerTemplateList(workspaceId)
  const categoryItems = templateCategoryItems(templates ?? [])
  return (
    <div className="flex shrink-0 flex-col gap-3 md:flex-row md:items-center">
      <InputGroup className="md:flex-1">
        <InputGroupAddon>
          <Icon name="search" />
        </InputGroupAddon>
        <InputGroupInput
          placeholder="Search templates"
          value={search}
          onChange={(e) => onSearchChange(e.target.value)}
        />
      </InputGroup>
      <Select
        items={categoryItems}
        value={category}
        onValueChange={(v) => onCategoryChange(v ?? ALL_CATEGORIES)}
      >
        <SelectTrigger className="w-full md:w-52">
          <SelectValue />
        </SelectTrigger>
        <SelectContent>
          {categoryItems.map((item) => (
            <SelectItem key={item.value} value={item.value}>
              {item.label}
            </SelectItem>
          ))}
        </SelectContent>
      </Select>
    </div>
  )
}
