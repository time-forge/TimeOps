import type { AppEnvironment, Environment } from "@/@types/models"
import { Icon } from "@/components/shared/icons"
import { ToneBadge } from "@/components/shared/status"
import { Badge } from "@/components/ui/badge"
import { hexBadgeStyle, isTone } from "@/lib/color"
import { cn } from "@/lib/utils"

/** An environment's name in its colour (theme tone or picked #rrggbb), with a lock when protected. */
export function EnvironmentBadge({
  environment,
  className,
}: {
  environment: Pick<AppEnvironment | Environment, "name" | "color" | "protected">
  className?: string
}) {
  const content = (
    <>
      {environment.protected && <Icon name="lock" className="size-3" />}
      {environment.name}
    </>
  )
  return isTone(environment.color) ? (
    <ToneBadge tone={environment.color} className={className}>
      {content}
    </ToneBadge>
  ) : (
    <Badge
      variant="outline"
      className={cn("font-mono text-[11px]", className)}
      style={hexBadgeStyle(environment.color)}
    >
      {content}
    </Badge>
  )
}
