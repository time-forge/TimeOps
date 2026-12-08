import { useState } from "react"
import { Layers } from "lucide-react"

import { cn } from "@/lib/utils"

/**
 * A Docker template's logo, `public/icons/db/<icon>.svg` by the template's `icon` slug. Without an icon, or when the file
 * is missing, it shows `fallback` (nothing by default).
 */
export function TemplateLogo({
  icon,
  className,
  fallback = null,
}: {
  icon: string | null
  className?: string
  fallback?: React.ReactNode
}) {
  const [failed, setFailed] = useState(false)
  if (!icon || failed) return fallback
  return (
    <img
      src={`/icons/db/${icon}.svg`}
      alt=""
      className={cn("shrink-0 object-contain", className)}
      onError={() => setFailed(true)}
    />
  )
}

/**
 * A Docker application's logo: its template's (`TemplateLogo`), else a generic muted icon of the same size, so names stay
 * aligned in lists (compose applications, templates without a logo).
 */
export function DockerAppLogo({ icon, className }: { icon: string | null; className?: string }) {
  return (
    <TemplateLogo
      icon={icon}
      className={className}
      fallback={
        <span
          className={cn(
            "flex shrink-0 items-center justify-center text-muted-foreground",
            className
          )}
          aria-hidden
        >
          <Layers className="size-[70%]" />
        </span>
      }
    />
  )
}
