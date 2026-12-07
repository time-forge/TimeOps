import { useEffect } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { Globe } from "lucide-react"
import { z } from "zod"

import type { DomainCertStatus } from "@/@types/models"
import { BaseDomainsTab } from "@/components/domains/base-domains"
import { CertificateStatus } from "@/components/domains/certificate-status"
import {
  DataListCard,
  ListPage,
  SortableHead,
  TablePagination,
} from "@/components/shared/data-list"
import { Icon } from "@/components/shared/icons"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { InputGroup, InputGroupAddon, InputGroupInput } from "@/components/ui/input-group"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { Skeleton } from "@/components/ui/skeleton"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { Tabs, TabsList, TabsTrigger } from "@/components/ui/tabs"
import { useGetDomainList } from "@/hooks/api/use-domain"
import { useDebouncedSearch } from "@/hooks/use-debounced"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { DEFAULT_PAGE_SIZE, MAX_PAGE, STICKY_HEADER, isPageSize } from "@/lib/data-list"
import {
  CERT_WARNING_DAYS,
  certLabel,
  dnsLabel,
  dnsTone,
  routeLabel,
  routeTone,
} from "@/lib/domain"

const ALL = "all"
const EXPIRING = "expiring"
const OVERDUE = "renewal_overdue"
/** `sortBy` values are response field names (the Api sorts by that property). */
const SORT_FIELDS = ["hostname", "certNotAfter", "certStatus", "createdAt"] as const
const CERT_FILTERS = ["pending", "issued", "staging", "failed", "not_checked", "none"] as const
const TABS = ["domains", "base"] as const
type Tab = (typeof TABS)[number]

const searchSchema = z.object({
  tab: z.enum(TABS).optional().catch(undefined),
  q: z.string().optional().catch(undefined),
  cert: z
    .enum([...CERT_FILTERS, EXPIRING, OVERDUE])
    .optional()
    .catch(undefined),
  page: z.coerce.number().int().min(1).max(MAX_PAGE).optional().catch(undefined),
  pageSize: z.coerce.number().int().refine(isPageSize).optional().catch(undefined),
  sortBy: z.enum(SORT_FIELDS).optional().catch(undefined),
  sortDesc: z.boolean().optional().catch(undefined),
})

export const Route = createFileRoute("/_app/domains/")({
  validateSearch: searchSchema,
  component: DomainsPage,
})

const SKELETON_ROWS = 4
const COLUMNS = 6

const certItems = [
  { value: ALL, label: "All certificates" },
  { value: EXPIRING, label: `Expiring within ${CERT_WARNING_DAYS} days` },
  { value: OVERDUE, label: "Renewal overdue" },
  ...CERT_FILTERS.map((s) => ({ value: s, label: certLabel[s as DomainCertStatus] })),
]

/** Domains (every domain with its certificate, read-only) and the base domains of the Docker hosts. */
function DomainsPage() {
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const tab: Tab = Route.useSearch().tab ?? "domains"
  const setTab = (next: Tab) =>
    void navigate({
      to: ".",
      search: { tab: next === "domains" ? undefined : next },
      replace: true,
    })

  return (
    <ListPage>
      <div className="flex shrink-0 flex-col justify-between gap-3 border-b pb-3 sm:flex-row sm:items-center">
        <div>
          <h1 className="text-page-title">Domains</h1>
          <p className="mt-1 text-xs text-muted-foreground">
            {tab === "domains"
              ? "Every domain of this workspace and the certificate its proxy serves. Add or change a domain on its application's Domains tab."
              : "Base domains of the Docker hosts: one wildcard DNS record, then names under it for every application."}
          </p>
        </div>
      </div>
      <Tabs value={tab} onValueChange={(next) => setTab(next as Tab)}>
        <TabsList variant="line" className="w-full justify-start gap-4 border-b">
          <TabsTrigger value="domains" className="flex-none">
            Domains
          </TabsTrigger>
          <TabsTrigger value="base" className="flex-none">
            Base domains
          </TabsTrigger>
        </TabsList>
      </Tabs>
      {tab === "domains" ? (
        <DomainList workspaceId={workspaceId} />
      ) : (
        <BaseDomainsTab workspaceId={workspaceId} />
      )}
    </ListPage>
  )
}

/** Every domain of the workspace with its certificate (read-only: domains are edited on their application). */
function DomainList({ workspaceId }: { workspaceId?: string }) {
  const navigate = useNavigate()
  const search = Route.useSearch()
  const pageSize = search.pageSize ?? DEFAULT_PAGE_SIZE
  const page = search.page ?? 1
  const expiring = search.cert === EXPIRING
  const overdue = search.cert === OVERDUE
  const { data, isLoading, error } = useGetDomainList(workspaceId, {
    page,
    pageSize,
    search: search.q,
    certStatus: search.cert && !expiring && !overdue ? search.cert : undefined,
    expiringWithinDays: expiring ? CERT_WARNING_DAYS : undefined,
    renewalOverdue: overdue || undefined,
    sortBy: search.sortBy ?? (expiring ? "certNotAfter" : undefined),
    sortDesc: search.sortDesc,
  })
  const visible = data?.items ?? []
  const filtering = Boolean(search.q || search.cert)

  const setSearch = (next: Partial<z.infer<typeof searchSchema>>, resetPage = true) =>
    void navigate({
      to: ".",
      search: (prev) => ({ ...prev, ...next, ...(resetPage ? { page: undefined } : {}) }),
      replace: true,
    })
  const clear = () => setSearch({ q: undefined, cert: undefined })

  const [text, setText] = useDebouncedSearch(search.q, (q) => setSearch({ q }))
  const pages = data ? Math.max(1, Math.ceil(data.total / pageSize)) : 1
  useEffect(() => {
    if (data && page > pages) setSearch({ page: pages }, false)
    // eslint-disable-next-line react-hooks/exhaustive-deps -- reacts to the loaded total only
  }, [data, page, pages])

  return (
    <>
      <div className="flex shrink-0 flex-wrap items-center gap-2.5">
        <InputGroup className="w-full sm:w-72">
          <InputGroupAddon>
            <Icon name="search" />
          </InputGroupAddon>
          <InputGroupInput
            placeholder="Search domains..."
            value={text}
            onChange={(e) => setText(e.target.value)}
          />
        </InputGroup>
        <Select
          items={certItems}
          value={search.cert ?? ALL}
          onValueChange={(value) =>
            setSearch({
              cert:
                value && value !== ALL
                  ? (value as z.infer<typeof searchSchema>["cert"])
                  : undefined,
            })
          }
        >
          <SelectTrigger className="w-60" aria-label="Certificate">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {certItems.map((item) => (
              <SelectItem key={item.value} value={item.value}>
                {item.label}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
        {filtering && (
          <Button variant="ghost" onClick={clear}>
            <Icon name="close" data-icon="inline-start" />
            Reset
          </Button>
        )}
        {data && (
          <span className="ml-auto font-mono text-xs text-muted-foreground tabular-nums">
            {data.total} {data.total === 1 ? "domain" : "domains"}
          </span>
        )}
      </div>

      {error && (
        <div
          role="alert"
          className="shrink-0 rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
        >
          {getErrorMessage(error)}
        </div>
      )}

      <DataListCard
        footer={
          data &&
          (data.total > 0 || page > 1) && (
            <TablePagination
              page={page}
              pageSize={pageSize}
              total={data.total}
              noun="domains"
              onPageChange={(next) => setSearch({ page: next }, false)}
              onPageSizeChange={(size) => setSearch({ pageSize: size })}
            />
          )
        }
      >
        <Table containerClassName="md:h-full md:overflow-auto">
          <TableHeader className={STICKY_HEADER}>
            <TableRow>
              <SortableHead field="hostname" sort={search} onSort={setSearch} className="px-4">
                Domain
              </SortableHead>
              <TableHead className="px-4">Application</TableHead>
              <TableHead className="px-4">Route</TableHead>
              <TableHead className="px-4">DNS</TableHead>
              <SortableHead field="certStatus" sort={search} onSort={setSearch} className="px-4">
                Certificate
              </SortableHead>
              <SortableHead
                field="certNotAfter"
                sort={search}
                onSort={setSearch}
                className="px-4 text-right"
              >
                Expires
              </SortableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {isLoading || !workspaceId ? (
              Array.from({ length: SKELETON_ROWS }).map((_, i) => (
                <TableRow key={i}>
                  {Array.from({ length: COLUMNS }).map((__, j) => (
                    <TableCell key={j} className="px-4 py-3.5">
                      <Skeleton className="h-4 w-20" />
                    </TableCell>
                  ))}
                </TableRow>
              ))
            ) : visible.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={COLUMNS} className="py-12 text-center text-muted-foreground">
                  <div className="mx-auto max-w-xs space-y-3 whitespace-normal">
                    <div className="mx-auto flex size-10 items-center justify-center rounded-full bg-muted">
                      <Globe className="size-5" />
                    </div>
                    <p className="text-sm font-semibold text-foreground">
                      {filtering ? "No domains match your filters" : "No domains yet"}
                    </p>
                    <p className="text-xs">
                      {filtering
                        ? "Clear the filters or change your search."
                        : "Add a domain on a Docker app's Domains tab."}
                    </p>
                    {filtering ? (
                      <Button variant="outline" onClick={clear}>
                        Clear filters
                      </Button>
                    ) : (
                      <Button variant="outline" render={<Link to="/docker-apps" />}>
                        Open Docker apps
                      </Button>
                    )}
                  </div>
                </TableCell>
              </TableRow>
            ) : (
              visible.map((d) => (
                <TableRow key={d.id}>
                  <TableCell className="px-4 py-3 whitespace-normal">
                    <a
                      href={`${d.https ? "https" : "http"}://${d.hostname}${d.path === "/" ? "" : d.path}`}
                      target="_blank"
                      rel="noreferrer"
                      className="font-mono text-xs font-medium hover:underline"
                    >
                      {d.hostname}
                      {d.path !== "/" && <span className="text-subtle-foreground">{d.path}</span>}
                    </a>
                    {d.generated && (
                      <ToneBadge tone="muted" className="ml-2">
                        generated
                      </ToneBadge>
                    )}
                  </TableCell>
                  <TableCell className="px-4">
                    <Link
                      to="/docker-apps/$appId"
                      params={{ appId: d.appId }}
                      search={{ tab: "domains" }}
                      className="font-medium hover:underline"
                    >
                      {d.appName}
                    </Link>
                    <div className="font-mono text-xs text-subtle-foreground">{d.targetName}</div>
                  </TableCell>
                  <TableCell className="px-4">
                    <ToneBadge tone={routeTone[d.routeStatus]}>
                      {routeLabel[d.routeStatus]}
                    </ToneBadge>
                  </TableCell>
                  <TableCell className="px-4">
                    <ToneBadge tone={dnsTone[d.dnsStatus]}>{dnsLabel[d.dnsStatus]}</ToneBadge>
                  </TableCell>
                  <TableCell className="px-4 whitespace-normal">
                    <CertificateStatus cert={d} />
                  </TableCell>
                  <TableCell className="px-4 text-right text-xs whitespace-nowrap text-muted-foreground tabular-nums">
                    {d.certNotAfter ? new Date(d.certNotAfter).toLocaleDateString() : "—"}
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </DataListCard>
    </>
  )
}
