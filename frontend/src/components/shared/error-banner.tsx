import type { ReactNode } from "react"

import { Icon } from "@/components/shared/icons"
import { IconButton } from "@/components/shared/icon-button"
import { cn } from "@/lib/utils"

/**
 * An inline error (Dockyard mockup): icon, optional title and error code, the message, an optional action and dismiss.
 * `warning` for a temporary condition (host unreachable), `error` otherwise.
 */
export function ErrorBanner({
  title,
  code,
  message,
  tone = "error",
  action,
  onDismiss,
  className,
}: {
  title?: string
  code?: string | null
  message: string
  tone?: "error" | "warning"
  action?: ReactNode
  onDismiss?: () => void
  className?: string
}) {
  const color = tone === "warning" ? "text-warning" : "text-destructive"
  return (
    <div
      role="alert"
      className={cn(
        "flex items-start justify-between gap-4 rounded-lg border px-4 py-3",
        tone === "warning"
          ? "border-warning/30 bg-warning/10"
          : "border-destructive/20 bg-destructive/10",
        className
      )}
    >
      <div className="flex min-w-0 items-start gap-3">
        <Icon name="warning" className={cn("mt-0.5 size-4 shrink-0", color)} />
        <div className="min-w-0 space-y-0.5">
          {(title || code) && (
            <div className="flex flex-wrap items-center gap-2 text-xs">
              {title && <span className="font-semibold text-foreground">{title}</span>}
              {title && code && (
                <span aria-hidden className="text-muted-foreground">
                  ·
                </span>
              )}
              {code && <span className={cn("font-mono", color)}>{code}</span>}
            </div>
          )}
          <p className="text-sm leading-snug text-foreground">{message}</p>
        </div>
      </div>
      {(action || onDismiss) && (
        <div className="flex shrink-0 items-center gap-2">
          {action}
          {onDismiss && <IconButton icon="close" label="Dismiss" onClick={onDismiss} />}
        </div>
      )}
    </div>
  )
}
