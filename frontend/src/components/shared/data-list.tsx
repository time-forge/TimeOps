import {
  ArrowDown,
  ArrowUp,
  ArrowUpDown,
  ChevronLeft,
  ChevronRight,
  ChevronsLeft,
  ChevronsRight,
} from "lucide-react"

import { Button } from "@/components/ui/button"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { TableHead } from "@/components/ui/table"
import { PAGE_SIZES } from "@/lib/data-list"
import { cn } from "@/lib/utils"

/**
 * A list page: header and toolbar stay put, the table card takes the remaining height (from `md` up; on small
 * screens the page scrolls as usual).
 */
export function ListPage({
  children,
  className,
}: {
  children: React.ReactNode
  className?: string
}) {
  return (
    <div className={cn("flex flex-col gap-4 p-6 md:h-full md:min-h-0", className)}>{children}</div>
  )
}

/**
 * The card around a list's table: only the table scrolls (give the `Table` `containerClassName="h-full
 * overflow-auto"` and a sticky header), the footer (pagination) stays at the bottom.
 */
export function DataListCard({
  children,
  footer,
}: {
  children: React.ReactNode
  footer?: React.ReactNode
}) {
  return (
    <div
      data-slot="data-list-card"
      className="flex flex-col overflow-hidden rounded-xl border bg-card shadow-sm md:min-h-0 md:flex-1"
    >
      <div className="md:min-h-0 md:flex-1">{children}</div>
      {footer && <div className="shrink-0 border-t bg-muted/30 px-4 py-2.5">{footer}</div>}
    </div>
  )
}

type TablePaginationProps = {
  /** 1-based. */
  page: number
  pageSize: number
  total: number
  onPageChange: (page: number) => void
  onPageSizeChange: (pageSize: number) => void
  /** Plural noun for the count ("servers"). */
  noun: string
}

export function TablePagination({
  page,
  pageSize,
  total,
  onPageChange,
  onPageSizeChange,
  noun,
}: TablePaginationProps) {
  const pages = Math.max(1, Math.ceil(total / pageSize))
  const from = total === 0 ? 0 : (page - 1) * pageSize + 1
  const to = Math.min(total, page * pageSize)
  const sizes = PAGE_SIZES.map((size) => ({ value: String(size), label: String(size) }))

  return (
    <div className="flex flex-wrap items-center justify-between gap-3 text-xs text-muted-foreground">
      <span>
        {total === 0 ? (
          `No ${noun}`
        ) : (
          <>
            <span className="font-medium text-foreground">
              {from}–{to}
            </span>{" "}
            of <span className="font-medium text-foreground">{total}</span> {noun}
          </>
        )}
      </span>
      <div className="flex items-center gap-4">
        <div className="flex items-center gap-2">
          <span>Rows per page</span>
          <Select
            items={sizes}
            value={String(pageSize)}
            onValueChange={(value) => value && onPageSizeChange(Number(value))}
          >
            <SelectTrigger size="sm" className="w-18">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {sizes.map((size) => (
                <SelectItem key={size.value} value={size.value}>
                  {size.label}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>
        <span>
          Page <span className="font-medium text-foreground">{Math.min(page, pages)}</span> of{" "}
          <span className="font-medium text-foreground">{pages}</span>
        </span>
        <div className="flex items-center gap-1">
          <Button
            variant="outline"
            size="icon-sm"
            aria-label="First page"
            disabled={page <= 1}
            onClick={() => onPageChange(1)}
          >
            <ChevronsLeft />
          </Button>
          <Button
            variant="outline"
            size="icon-sm"
            aria-label="Previous page"
            disabled={page <= 1}
            onClick={() => onPageChange(page - 1)}
          >
            <ChevronLeft />
          </Button>
          <Button
            variant="outline"
            size="icon-sm"
            aria-label="Next page"
            disabled={page >= pages}
            onClick={() => onPageChange(page + 1)}
          >
            <ChevronRight />
          </Button>
          <Button
            variant="outline"
            size="icon-sm"
            aria-label="Last page"
            disabled={page >= pages}
            onClick={() => onPageChange(pages)}
          >
            <ChevronsRight />
          </Button>
        </div>
      </div>
    </div>
  )
}

export type SortState<F extends string> = { sortBy?: F; sortDesc?: boolean }

/**
 * A column header that sorts the list: click → ascending, again → descending, again → back to the list's default
 * order (no `sortBy`).
 */
export function SortableHead<F extends string>({
  field,
  sort,
  onSort,
  children,
  className,
}: {
  field: F
  sort: SortState<F>
  onSort: (next: SortState<F>) => void
  children: React.ReactNode
  className?: string
}) {
  const active = sort.sortBy === field
  const next: SortState<F> = !active
    ? { sortBy: field, sortDesc: undefined }
    : !sort.sortDesc
      ? { sortBy: field, sortDesc: true }
      : { sortBy: undefined, sortDesc: undefined }
  const Icon = !active ? ArrowUpDown : sort.sortDesc ? ArrowDown : ArrowUp

  return (
    <TableHead
      className={className}
      aria-sort={!active ? "none" : sort.sortDesc ? "descending" : "ascending"}
    >
      <button
        type="button"
        className={cn(
          "-mx-1 inline-flex items-center gap-1 rounded px-1 hover:text-foreground",
          active && "text-foreground"
        )}
        onClick={() => onSort(next)}
      >
        {children}
        <Icon className={cn("size-3", !active && "opacity-40")} />
      </button>
    </TableHead>
  )
}
