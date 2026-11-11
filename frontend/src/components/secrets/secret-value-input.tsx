import { useState } from "react"

import { IconButton } from "@/components/shared/icon-button"
import { Textarea } from "@/components/ui/textarea"
import { cn } from "@/lib/utils"

/**
 * A secret value: multi-line (keys and certificates), masked until "Show". Never trimmed or reformatted: the Api stores
 * it byte for byte.
 */
export function SecretValueInput({ className, ...props }: React.ComponentProps<"textarea">) {
  const [shown, setShown] = useState(false)
  return (
    <div className="relative">
      <Textarea
        rows={3}
        spellCheck={false}
        autoComplete="off"
        autoCorrect="off"
        autoCapitalize="off"
        className={cn(
          "max-h-48 min-h-20 pr-10 font-mono text-xs",
          !shown && "[-webkit-text-security:disc]",
          className
        )}
        {...props}
      />
      {/* The icon shows the action (eye-off = hide), like the password field. */}
      <IconButton
        icon={shown ? "hide" : "show"}
        label={shown ? "Hide value" : "Show value"}
        className="absolute top-1.5 right-1.5"
        onClick={() => setShown((s) => !s)}
      />
    </div>
  )
}
