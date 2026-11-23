import { useMemo, useState } from "react"
import { createFileRoute } from "@tanstack/react-router"
import { Package } from "lucide-react"
import { z } from "zod"

import type { ChartSummary } from "@/@types/models"
import { type ChartTarget, ChartDetailSheet } from "@/components/charts/chart-detail-sheet"
import { DataListCard, ListPage } from "@/components/shared/data-list"
import { IconButton } from "@/components/shared/icon-button"
import { Icon } from "@/components/shared/icons"
import { QueryState } from "@/components/shared/query-state"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import {
  Combobox,
  ComboboxContent,
  ComboboxEmpty,
  ComboboxInput,
  ComboboxItem,
  ComboboxList,
} from "@/components/ui/combobox"
import { InputGroup, InputGroupAddon, InputGroupInput } from "@/components/ui/input-group"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import {
  useGetChartList,
  useGetChartRepositories,
  useRefreshChartList,
} from "@/hooks/api/use-chart"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { chartIconUrl, normalizeRepoUrl } from "@/lib/chart"
import { STICKY_HEADER } from "@/lib/data-list"
import { formatAgo } from "@/lib/format"

const searchSchema = z.object({
  repo: z.string().optional().catch(undefined),
  q: z.string().optional().catch(undefined),
  chart: z.string().optional().catch(undefined),
  version: z.string().optional().catch(undefined),
})

export const Route = createFileRoute("/_app/charts/")({
  validateSearch: searchSchema,
  component: ChartsPage,
})

const SKELETON_ROWS = 6
const COLUMNS = 5

/**
 * Helm charts of a public repository (docs/api/charts.md), read live from its index.yaml; nothing is saved. The
 * repository, search and open chart live in the URL, so a link opens the same view.
 */
function ChartsPage() {
  const workspaceId = useWorkspaceId()
  const search = Route.useSearch()
  const navigate = Route.useNavigate()
  const repositories = useGetChartRepositories(workspaceId)
  const list = useGetChartList(workspaceId, search.repo)
  const refresh = useRefreshChartList(workspaceId)
  const [typed, setTyped] = useState(search.repo ?? "")

  const setSearch = (next: Partial<z.infer<typeof searchSchema>>) =>
    void navigate({ search: (prev) => ({ ...prev, ...next }), replace: true })

  const openRepo = (url: string) => {
    const repo = normalizeRepoUrl(url)
    setTyped(repo)
    if (repo) setSearch({ repo, q: undefined, chart: undefined, version: undefined })
  }

  const options = useMemo(() => repositories.data ?? [], [repositories.data])
  const labels = useMemo(() => new Map(options.map((o) => [o.url, o.name ?? null])), [options])
  const items = useMemo(() => {
    const urls = options.map((o) => o.url)
    const typedUrl = normalizeRepoUrl(typed)
    return typedUrl && !urls.includes(typedUrl) ? [typedUrl, ...urls] : urls
  }, [options, typed])

  const query = (search.q ?? "").trim().toLowerCase()
  const charts = (list.data?.charts ?? []).filter(
    (c) =>
      !query ||
      c.name.toLowerCase().includes(query) ||
      (c.description ?? "").toLowerCase().includes(query)
  )
  const target: ChartTarget | null =
    search.repo && search.chart ? { repo: search.repo, name: search.chart } : null

  return (
    <ListPage>
      <div className="flex shrink-0 flex-col gap-3 border-b pb-3">
        <div>
          <div className="flex items-center gap-2.5">
            <h1 className="text-xl font-bold tracking-tight">Charts</h1>
            {list.data && (
              <span className="rounded-full border bg-muted px-2 py-0.5 font-mono text-[11px] text-muted-foreground">
                {list.data.charts.length} charts
              </span>
            )}
          </div>
          <p className="mt-1 text-xs text-muted-foreground">
            Helm charts of a public repository, read live from its index.yaml. Open one for its
            README and default values, then create an application from it.
          </p>
        </div>
        <div className="flex flex-col gap-2 sm:flex-row sm:items-center">
          <Combobox
            items={items}
            value={search.repo ?? null}
            onValueChange={(value) => value && openRepo(value as string)}
            inputValue={typed}
            onInputValueChange={setTyped}
          >
            <ComboboxInput
              className="w-full sm:w-[28rem]"
              placeholder="Repository URL, e.g. https://charts.jetstack.io"
              aria-label="Repository URL"
              autoComplete="off"
              spellCheck={false}
              onKeyDown={(e) => {
                if (e.key === "Enter" && typed.trim()) openRepo(typed)
              }}
            />
            <ComboboxContent>
              <ComboboxEmpty>Type the repository's URL (the one serving index.yaml).</ComboboxEmpty>
              <ComboboxList>
                {(url: string) => {
                  const option = options.find((o) => o.url === url)
                  return (
                    <ComboboxItem key={url} value={url}>
                      <div className="flex min-w-0 flex-col">
                        <span className="truncate font-mono text-xs">{url}</span>
                        <span className="text-[11px] text-muted-foreground">
                          {[
                            labels.get(url),
                            option?.appCount
                              ? `${option.appCount} application${option.appCount === 1 ? "" : "s"}`
                              : null,
                            option ? null : "load this URL",
                          ]
                            .filter(Boolean)
                            .join(" · ")}
                        </span>
                      </div>
                    </ComboboxItem>
                  )
                }}
              </ComboboxList>
            </ComboboxContent>
          </Combobox>
          <Button
            variant="outline"
            disabled={!typed.trim() || normalizeRepoUrl(typed) === search.repo}
            onClick={() => openRepo(typed)}
          >
            Load
          </Button>
          {search.repo && (
            <>
              <InputGroup className="sm:ml-auto sm:w-64">
                <InputGroupAddon>
                  <Icon name="search" />
                </InputGroupAddon>
                <InputGroupInput
                  placeholder="Search charts..."
                  value={search.q ?? ""}
                  onChange={(e) => setSearch({ q: e.target.value || undefined })}
                />
              </InputGroup>
              <IconButton
                icon="refresh"
                label="Read the repository again"
                spin={refresh.isPending}
                disabled={refresh.isPending}
                onClick={() => refresh.mutate(search.repo!)}
              />
            </>
          )}
        </div>
        {list.data && (
          <p className="text-[11px] text-muted-foreground">
            Read {formatAgo(list.data.fetchedAt)} from{" "}
            <span className="font-mono">{list.data.repoUrl}</span>
          </p>
        )}
      </div>

      {list.error && (
        <div className="shrink-0">
          <QueryState isLoading={false} error={list.error} />
        </div>
      )}

      <DataListCard>
        <Table className="text-xs" containerClassName="md:h-full md:overflow-auto">
          <TableHeader className={STICKY_HEADER}>
            <TableRow className="bg-muted/50 text-[11px] hover:bg-muted/50">
              <TableHead className="px-4">Name</TableHead>
              <TableHead className="px-4">Description</TableHead>
              <TableHead className="px-4">Version</TableHead>
              <TableHead className="px-4">App version</TableHead>
              <TableHead className="px-4 text-right">Versions</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {!search.repo ? (
              <EmptyRow
                title="Pick a repository"
                text="Choose one of the suggestions or a repository your applications use, or type the URL of any public Helm repository."
              />
            ) : list.isLoading ? (
              Array.from({ length: SKELETON_ROWS }).map((_, i) => (
                <TableRow key={i} className="animate-pulse">
                  {Array.from({ length: COLUMNS }).map((__, j) => (
                    <TableCell key={j} className="px-4 py-3.5">
                      <div className="h-4 w-20 rounded-md bg-muted" />
                    </TableCell>
                  ))}
                </TableRow>
              ))
            ) : list.data && charts.length === 0 ? (
              <EmptyRow
                title={query ? "No chart matches" : "This repository has no charts"}
                text={
                  query
                    ? "Try another name or word of the description."
                    : "Its index.yaml lists no chart."
                }
              />
            ) : (
              charts.map((chart) => (
                <ChartRow
                  key={chart.name}
                  chart={chart}
                  onOpen={() => setSearch({ chart: chart.name, version: undefined })}
                />
              ))
            )}
          </TableBody>
        </Table>
      </DataListCard>

      <ChartDetailSheet
        target={target}
        version={search.version}
        onVersionChange={(version) => setSearch({ version })}
        onOpenChange={(open) => !open && setSearch({ chart: undefined, version: undefined })}
      />
    </ListPage>
  )
}

function ChartRow({ chart, onOpen }: { chart: ChartSummary; onOpen: () => void }) {
  const icon = chartIconUrl(chart.icon)
  const [iconFailed, setIconFailed] = useState(false)
  return (
    <TableRow className="cursor-pointer" onClick={onOpen}>
      <TableCell className="px-4 py-2.5">
        <div className="flex items-center gap-2.5">
          <div className="flex size-6 shrink-0 items-center justify-center">
            {icon && !iconFailed ? (
              <img
                src={icon}
                alt=""
                loading="lazy"
                referrerPolicy="no-referrer"
                className="size-5 object-contain"
                onError={() => setIconFailed(true)}
              />
            ) : (
              <Package className="size-4 text-muted-foreground" />
            )}
          </div>
          <span className="font-mono font-semibold">{chart.name}</span>
          {chart.deprecated && <ToneBadge tone="warning">deprecated</ToneBadge>}
        </div>
      </TableCell>
      <TableCell
        className="max-w-xl truncate px-4 text-muted-foreground"
        title={chart.description ?? undefined}
      >
        {chart.description}
      </TableCell>
      <TableCell className="px-4 font-mono">{chart.latestVersion}</TableCell>
      <TableCell className="px-4 font-mono text-muted-foreground">
        {chart.latestAppVersion}
      </TableCell>
      <TableCell className="px-4 text-right font-mono text-muted-foreground">
        {chart.versionCount}
      </TableCell>
    </TableRow>
  )
}

function EmptyRow({ title, text }: { title: string; text: string }) {
  return (
    <TableRow className="hover:bg-transparent">
      <TableCell colSpan={COLUMNS} className="py-12 text-center text-muted-foreground">
        <div className="mx-auto max-w-sm space-y-3 whitespace-normal">
          <div className="mx-auto flex size-10 items-center justify-center rounded-full bg-muted">
            <Package className="size-5" />
          </div>
          <p className="text-sm font-semibold text-foreground">{title}</p>
          <p className="text-xs">{text}</p>
        </div>
      </TableCell>
    </TableRow>
  )
}
