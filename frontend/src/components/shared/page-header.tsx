import { Badge } from "@/components/ui/badge"
import { cn } from "@/lib/utils"

type PageHeaderProps = {
  title: React.ReactNode
  /** Before the title (a resource kind's icon). */
  icon?: React.ReactNode
  description?: React.ReactNode
  /** Next to the title: a `PageCount`, a freshness hint. */
  meta?: React.ReactNode
  actions?: React.ReactNode
  /** Line under the header. List pages turn it off: their table (`DataListCard`) has its own top border. */
  divider?: boolean
  className?: string
}

/** The title block of every page (docs/ui.md "Layout"): title, meta, description, actions on the right. */
export function PageHeader({
  title,
  icon,
  description,
  meta,
  actions,
  divider = true,
  className,
}: PageHeaderProps) {
  return (
    <div
      className={cn(
        "flex shrink-0 flex-col justify-between gap-3 sm:flex-row sm:items-center",
        divider && "border-b pb-4",
        className
      )}
    >
      <div className="min-w-0">
        <div className="flex flex-wrap items-center gap-2.5">
          {icon}
          <h1 className="truncate text-page-title">{title}</h1>
          {meta}
        </div>
        {description && <p className="mt-1 text-xs text-muted-foreground">{description}</p>}
      </div>
      {actions && <div className="flex shrink-0 flex-wrap items-center gap-2">{actions}</div>}
    </div>
  )
}

/** The item count next to a list page's title ("3 servers"); "…" while loading. */
export function PageCount({ children }: { children: React.ReactNode }) {
  return (
    <Badge variant="outline" className="bg-muted font-mono font-normal text-muted-foreground">
      {children}
    </Badge>
  )
}
