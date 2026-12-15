import { ArrowDown, ArrowUp, ArrowUpDown } from "lucide-react"

import { IconButton } from "@/components/shared/icon-button"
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
 * A list page: header and toolbar stay put, the table takes the remaining height and runs edge to edge (from `md`
 * up; on small screens the page scrolls as usual). Header and toolbar keep the page's side padding.
 */
export function ListPage({
  children,
  className,
}: {
  children: React.ReactNode
  className?: string
}) {
  return (
    <div className={cn("flex flex-col gap-4 px-6 pt-5 md:h-full md:min-h-0", className)}>
      {children}
    </div>
  )
}

/**
 * The table area of a list page: full width (it cancels the page's side padding), no box, flush
 * with the bottom; only the table scrolls (give the `Table` `containerClassName="h-full overflow-auto"` and a sticky
 * header) and the footer (pagination) stays right below it. The first and last columns get the page padding so their
 * text lines up with the header.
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
      className="-mx-6 flex flex-col border-t md:min-h-0 md:flex-1 [&_tr>*:first-child]:pl-6 [&_tr>*:last-child]:pr-6"
    >
      <div className="md:min-h-0 md:flex-1">{children}</div>
      {footer && <div className="shrink-0 border-t bg-background/60 px-6 py-2.5">{footer}</div>}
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
          <IconButton
            icon="first"
            label="First page"
            variant="outline"
            disabled={page <= 1}
            onClick={() => onPageChange(1)}
          />
          <IconButton
            icon="previous"
            label="Previous page"
            variant="outline"
            disabled={page <= 1}
            onClick={() => onPageChange(page - 1)}
          />
          <IconButton
            icon="next"
            label="Next page"
            variant="outline"
            disabled={page >= pages}
            onClick={() => onPageChange(page + 1)}
          />
          <IconButton
            icon="last"
            label="Last page"
            variant="outline"
            disabled={page >= pages}
            onClick={() => onPageChange(pages)}
          />
        </div>
      </div>
    </div>
  )
}

/**
 * Footer of a short list inside a card (page x of y, previous / next): the list is cut into pages instead of getting
 * a scrollbar of its own inside a page that scrolls. Nothing when everything fits on one page.
 */
export function CompactPagination({
  page,
  pages,
  onPageChange,
  previousLabel = "Previous page",
  nextLabel = "Next page",
}: {
  /** 1-based. */
  page: number
  pages: number
  onPageChange: (page: number) => void
  previousLabel?: string
  nextLabel?: string
}) {
  if (pages <= 1) return null
  return (
    <div className="flex items-center justify-between border-t px-4 py-2 text-xs text-muted-foreground tabular-nums">
      <span>
        Page {page} of {pages}
      </span>
      <div className="flex items-center gap-1">
        <IconButton
          icon="previous"
          label={previousLabel}
          variant="outline"
          disabled={page <= 1}
          onClick={() => onPageChange(page - 1)}
        />
        <IconButton
          icon="next"
          label={nextLabel}
          variant="outline"
          disabled={page >= pages}
          onClick={() => onPageChange(page + 1)}
        />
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
          "group/sort -mx-1 inline-flex items-center gap-1 rounded-md px-1 hover:text-foreground",
          active && "text-foreground"
        )}
        onClick={() => onSort(next)}
      >
        {children}
        {/* Headers are plain text: the arrows show on the sorted column, the others on hover only. */}
        <Icon
          className={cn(
            "size-3",
            !active && "opacity-0 group-hover/sort:opacity-50 group-focus-visible/sort:opacity-50"
          )}
        />
      </button>
    </TableHead>
  )
}
