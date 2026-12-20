import { Icon } from "@/components/shared/icons"
import { Button } from "@/components/ui/button"
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"
import { cn } from "@/lib/utils"

/**
 * The frame of a node in a resource graph: border, selection, dimming, the ⋮ menu and the collapse tag. What is inside
 * (icon, name, chips) belongs to the runtime's own card.
 */
export function ResourceNodeShell({
  size,
  name,
  label,
  selected,
  dimmed,
  childCount,
  collapsed,
  onToggle,
  onOpen,
  menu,
  children,
}: {
  size: { width: number; height: number }
  /** Shown in the menu's and the collapse tag's accessible names. */
  name: string
  /** The card's accessible name (kind and name). */
  label: string
  selected: boolean
  dimmed: boolean
  childCount: number
  collapsed: boolean
  onToggle: () => void
  /** Click or Enter on the card; without it the card is not a button. */
  onOpen?: () => void
  /** Items of the ⋮ menu (DropdownMenuItem); none = no menu. */
  menu?: React.ReactNode
  children: React.ReactNode
}) {
  const open = onOpen
    ? {
        role: "button",
        tabIndex: 0,
        onClick: onOpen,
        onKeyDown: (e: React.KeyboardEvent) => {
          if (e.target !== e.currentTarget || (e.key !== "Enter" && e.key !== " ")) return
          e.preventDefault()
          onOpen()
        },
      }
    : { role: "group" }

  return (
    <div className={cn("relative transition-opacity", dimmed && "opacity-35")}>
      <div
        {...open}
        aria-label={label}
        style={{ width: size.width, height: size.height }}
        className={cn(
          "flex items-center gap-2.5 rounded-lg border bg-card px-3 py-2 text-card-foreground shadow-sm transition-all select-none",
          onOpen && "cursor-pointer hover:border-primary/60",
          selected && "border-primary ring-2 ring-primary"
        )}
      >
        {children}
      </div>

      {menu && (
        <div
          className="nodrag nopan absolute top-1.5 right-2 z-10"
          onKeyDown={(e) => e.stopPropagation()}
        >
          <DropdownMenu>
            <DropdownMenuTrigger
              render={
                <Button
                  variant="ghost"
                  size="icon-xs"
                  className="text-muted-foreground"
                  aria-label={`Actions for ${name}`}
                  onClick={(e) => e.stopPropagation()}
                />
              }
            >
              <Icon name="more" />
            </DropdownMenuTrigger>
            <DropdownMenuContent align="end" className="w-48" onClick={(e) => e.stopPropagation()}>
              {menu}
            </DropdownMenuContent>
          </DropdownMenu>
        </div>
      )}

      {childCount > 0 && (
        <button
          type="button"
          aria-label={
            collapsed ? `Show ${childCount} children of ${name}` : `Hide children of ${name}`
          }
          title={collapsed ? `Show ${childCount} children` : "Hide children"}
          onClick={(e) => {
            e.stopPropagation()
            onToggle()
          }}
          className="nodrag nopan absolute top-1/2 -right-2.5 z-10 flex size-4 -translate-y-1/2 items-center justify-center rounded-full border border-muted-foreground/60 bg-muted text-xs leading-none font-bold text-foreground shadow-sm"
        >
          {collapsed ? "+" : "-"}
        </button>
      )}
    </div>
  )
}
