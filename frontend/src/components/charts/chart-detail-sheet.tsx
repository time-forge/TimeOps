import { useState } from "react"
import { Link } from "@tanstack/react-router"
import { Package } from "lucide-react"

import { YamlEditor } from "@/components/runs/yaml-editor"
import { IconButton } from "@/components/shared/icon-button"
import { Icon } from "@/components/shared/icons"
import { Markdown } from "@/components/shared/markdown"
import { QueryState } from "@/components/shared/query-state"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { Sheet, SheetContent, SheetDescription, SheetTitle } from "@/components/ui/sheet"
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/components/ui/tabs"
import { useGetChartDetail } from "@/hooks/api/use-chart"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { chartIconUrl, httpUrl } from "@/lib/chart"
import { formatAgo } from "@/lib/format"

export type ChartTarget = { repo: string; name: string }

/**
 * A chart of a repository (Lens "Helm chart" panel): version picker, metadata from index.yaml, README and default
 * values from the version's archive, and "Create application" with repository, chart and version filled in.
 */
export function ChartDetailSheet({
  target,
  version,
  onVersionChange,
  onOpenChange,
}: {
  target: ChartTarget | null
  version?: string
  onVersionChange: (version: string) => void
  onOpenChange: (open: boolean) => void
}) {
  return (
    <Sheet open={target !== null} onOpenChange={onOpenChange}>
      <SheetContent
        side="right"
        showCloseButton={false}
        className="w-full gap-0 data-[side=right]:w-full data-[side=right]:sm:max-w-3xl"
      >
        {target && (
          <ChartDetailBody
            target={target}
            version={version}
            onVersionChange={onVersionChange}
            onClose={() => onOpenChange(false)}
          />
        )}
      </SheetContent>
    </Sheet>
  )
}

function ChartDetailBody({
  target,
  version,
  onVersionChange,
  onClose,
}: {
  target: ChartTarget
  version?: string
  onVersionChange: (version: string) => void
  onClose: () => void
}) {
  const workspaceId = useWorkspaceId()
  const detail = useGetChartDetail(workspaceId, target.repo, target.name, version)
  const [tab, setTab] = useState("readme")
  const chart = detail.data
  const icon = chart ? chartIconUrl(chart.icon) : undefined
  const [iconFailed, setIconFailed] = useState(false)

  return (
    <>
      <div className="flex items-center gap-3 border-b px-4 py-3">
        <div className="flex size-10 shrink-0 items-center justify-center rounded-lg border bg-muted/50">
          {icon && !iconFailed ? (
            <img
              src={icon}
              alt=""
              referrerPolicy="no-referrer"
              className="size-7 object-contain"
              onError={() => setIconFailed(true)}
            />
          ) : (
            <Package className="size-5 text-muted-foreground" />
          )}
        </div>
        <div className="min-w-0 flex-1">
          <SheetTitle className="flex items-center gap-2 truncate font-mono text-sm">
            {target.name}
            {chart?.deprecated && <ToneBadge tone="warning">deprecated</ToneBadge>}
          </SheetTitle>
          <SheetDescription className="truncate text-xs">{target.repo}</SheetDescription>
        </div>
        <IconButton icon="close" label="Close" onClick={onClose} />
      </div>

      <div className="min-h-0 flex-1 overflow-y-auto">
        {detail.isLoading || detail.error || !chart ? (
          <div className="p-4">
            <QueryState isLoading={detail.isLoading} error={detail.error} />
          </div>
        ) : (
          <>
            <div className="space-y-4 border-b px-4 py-4">
              {chart.description && <p className="text-sm">{chart.description}</p>}
              <div className="flex flex-wrap items-center gap-2">
                <Select
                  items={chart.versions.map((v) => ({ value: v.version, label: v.version }))}
                  value={chart.version}
                  onValueChange={(value) => value && onVersionChange(value)}
                >
                  <SelectTrigger className="w-56 font-mono" aria-label="Version">
                    <SelectValue />
                  </SelectTrigger>
                  <SelectContent>
                    {chart.versions.map((v) => (
                      <SelectItem key={v.version} value={v.version}>
                        <span className="font-mono">{v.version}</span>
                        {v.appVersion && (
                          <span className="text-muted-foreground">app {v.appVersion}</span>
                        )}
                        {v.prerelease && <ToneBadge tone="info">pre-release</ToneBadge>}
                        {v.deprecated && <ToneBadge tone="warning">deprecated</ToneBadge>}
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
                <Button
                  render={
                    <Link
                      to="/applications/new"
                      search={{ repoUrl: chart.repoUrl, chart: chart.name, version: chart.version }}
                    />
                  }
                >
                  <Icon name="add" data-icon="inline-start" />
                  Create application
                </Button>
              </div>
              <dl className="grid grid-cols-[8rem_1fr] gap-x-3 gap-y-1.5 text-xs">
                <Meta label="App version">{chart.appVersion}</Meta>
                <Meta label="Kubernetes">{chart.kubeVersion}</Meta>
                <Meta label="Published">
                  {chart.created &&
                    `${formatAgo(chart.created)} (${new Date(chart.created).toLocaleDateString()})`}
                </Meta>
                <Meta label="Home">
                  <ExternalLink url={chart.home} />
                </Meta>
                <Meta label="Sources">
                  {chart.sources.length > 0 &&
                    chart.sources.map((s) => (
                      <div key={s}>
                        <ExternalLink url={s} />
                      </div>
                    ))}
                </Meta>
                <Meta label="Maintainers">
                  {chart.maintainers.length > 0 && chart.maintainers.map((m) => m.name).join(", ")}
                </Meta>
                <Meta label="Keywords">
                  {chart.keywords.length > 0 && (
                    <div className="flex flex-wrap gap-1">
                      {chart.keywords.map((k) => (
                        <ToneBadge key={k} tone="muted">
                          {k}
                        </ToneBadge>
                      ))}
                    </div>
                  )}
                </Meta>
              </dl>
            </div>

            <Tabs
              value={tab}
              onValueChange={(value) => setTab(value as string)}
              className="px-4 py-4"
            >
              <TabsList>
                <TabsTrigger value="readme">README</TabsTrigger>
                <TabsTrigger value="values">Default values</TabsTrigger>
              </TabsList>
              <TabsContent value="readme" className="pt-3">
                {chart.readme ? (
                  <>
                    {chart.readmeTruncated && <Truncated what="README" />}
                    <Markdown text={chart.readme} />
                  </>
                ) : (
                  <p className="text-sm text-muted-foreground">This chart has no README.</p>
                )}
              </TabsContent>
              <TabsContent value="values" className="pt-3">
                {chart.values ? (
                  <>
                    {chart.valuesTruncated && <Truncated what="values.yaml" />}
                    <div className="overflow-hidden rounded-md border">
                      <YamlEditor value={chart.values} readOnly />
                    </div>
                  </>
                ) : (
                  <p className="text-sm text-muted-foreground">This chart has no values.yaml.</p>
                )}
              </TabsContent>
            </Tabs>
          </>
        )}
      </div>
    </>
  )
}

function Meta({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <>
      <dt className="text-muted-foreground">{label}</dt>
      <dd className="min-w-0 break-words">
        {children || <span className="text-muted-foreground">—</span>}
      </dd>
    </>
  )
}

function ExternalLink({ url }: { url?: string | null }) {
  const safe = httpUrl(url)
  if (!safe) return null
  return (
    <a
      href={safe}
      target="_blank"
      rel="noopener noreferrer"
      className="text-primary-text hover:underline"
    >
      {safe}
    </a>
  )
}

function Truncated({ what }: { what: string }) {
  return (
    <p className="mb-3 flex items-center gap-1.5 text-xs text-warning">
      <Icon name="warning" className="size-3.5" />
      {what} is longer than 512 KiB; only the first 512 KiB is shown.
    </p>
  )
}
