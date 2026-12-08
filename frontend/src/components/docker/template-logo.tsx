import { useState } from "react"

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
