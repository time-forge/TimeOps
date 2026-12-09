import { STICKY_TOP, type StickyPadding } from "@/lib/sticky"
import { cn } from "@/lib/utils"

/**
 * A block that stays at the top while the page scrolls as usual (e.g. a detail page's header card and its tabs).
 * `padding` = the page's own padding, which the block covers: `list` (`px-6 pt-5`) or `detail` (`p-6`).
 */
export function StickyTop({
  padding,
  className,
  children,
}: {
  padding: StickyPadding
  className?: string
  children: React.ReactNode
}) {
  return <div className={cn(STICKY_TOP[padding], "flex flex-col", className)}>{children}</div>
}
