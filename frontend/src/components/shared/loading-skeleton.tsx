import { Skeleton } from "@/components/ui/skeleton"
import { TableCell, TableRow } from "@/components/ui/table"
import { cn } from "@/lib/utils"

/**
 * Bar widths of the middle columns, cycled by column and shifted by row so the placeholder looks like real data
 * (fixed, not random: no flicker when it renders again). Full class names, so Tailwind keeps them.
 */
const CELL_WIDTHS = ["w-24", "w-16", "w-32", "w-20", "w-28", "w-14"] as const
const NAME_WIDTHS = ["w-40", "w-32", "w-44", "w-36"] as const
const SUBLINE_WIDTHS = ["w-24", "w-16", "w-20"] as const

/** Responsive column classes of the grid, by its column count at full width. */
const GRID_COLUMNS = {
  1: "grid-cols-1",
  2: "grid-cols-1 md:grid-cols-2",
  3: "grid-cols-1 md:grid-cols-2 lg:grid-cols-3",
  4: "grid-cols-1 md:grid-cols-2 lg:grid-cols-4",
} as const

type TableProps = {
  type: "table"
  /** The table's column count (header cells), so the placeholder lines up with it. */
  columns: number
  rows?: number
  /** The last column holds row actions: a small square on the right instead of a bar. */
  actions?: boolean
  /** The first column shows a name and a shorter line under it (default), like most list rows. */
  twoLineName?: boolean
  /** The table starts with a selection checkbox column: a small square, then the name column. */
  selectable?: boolean
  /** Classes of every cell, to match the table's own cell padding (e.g. `px-4`). */
  cellClassName?: string
}

type GridProps = {
  type: "grid"
  items?: number
  /** Columns at full width (fewer on small screens). */
  columns?: keyof typeof GRID_COLUMNS
  className?: string
}

/**
 * The loading state of a table or a grid of cards. `table` renders rows for a `<TableBody>` (same columns and cell
 * padding as the table); `grid` renders cards with a logo, a title, two lines and a few badges.
 */
export function LoadingSkeleton(props: TableProps | GridProps) {
  return props.type === "table" ? <TableSkeleton {...props} /> : <GridSkeleton {...props} />
}

function TableSkeleton({
  columns,
  rows = 8,
  actions = false,
  twoLineName = true,
  selectable = false,
  cellClassName,
}: TableProps) {
  const nameColumn = selectable ? 1 : 0
  return (
    <>
      {Array.from({ length: rows }, (_, row) => (
        <TableRow key={row} className="hover:bg-transparent" aria-hidden>
          {Array.from({ length: columns }, (_, column) => {
            const last = column === columns - 1
            if (actions && last)
              return (
                <TableCell key={column} className={cn("py-3.5", cellClassName)}>
                  <Skeleton className="ml-auto size-6" />
                </TableCell>
              )
            if (selectable && column === 0)
              return (
                <TableCell key={column} className={cn("py-3.5", cellClassName)}>
                  <Skeleton className="size-4 rounded-sm" />
                </TableCell>
              )
            if (column === nameColumn)
              return (
                <TableCell key={column} className={cn("py-3.5", cellClassName)}>
                  <Skeleton className={cn("h-4", NAME_WIDTHS[row % NAME_WIDTHS.length])} />
                  {twoLineName && (
                    <Skeleton
                      className={cn("mt-2 h-3", SUBLINE_WIDTHS[(row + 1) % SUBLINE_WIDTHS.length])}
                    />
                  )}
                </TableCell>
              )
            return (
              <TableCell key={column} className={cn("py-3.5", cellClassName)}>
                <Skeleton className={cn("h-4", CELL_WIDTHS[(column + row) % CELL_WIDTHS.length])} />
              </TableCell>
            )
          })}
        </TableRow>
      ))}
    </>
  )
}

function GridSkeleton({ items = 6, columns = 3, className }: GridProps) {
  return (
    <div className={cn("grid gap-4", GRID_COLUMNS[columns], className)} aria-hidden>
      {Array.from({ length: items }, (_, item) => (
        <div key={item} className="flex flex-col gap-4 rounded-lg border bg-card p-5">
          <div className="flex items-start gap-4">
            <Skeleton className="size-12 shrink-0 rounded-lg" />
            <div className="flex-1 space-y-2">
              <Skeleton className={cn("h-5", NAME_WIDTHS[item % NAME_WIDTHS.length])} />
              <Skeleton className="h-3 w-full" />
              <Skeleton className="h-3 w-3/4" />
            </div>
          </div>
          <div className="flex gap-1.5">
            <Skeleton className="h-5 w-12 rounded-full" />
            <Skeleton className="h-5 w-16 rounded-full" />
          </div>
        </div>
      ))}
    </div>
  )
}
