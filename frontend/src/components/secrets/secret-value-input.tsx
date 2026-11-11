import { useState } from "react"
import { Eye, EyeOff } from "lucide-react"

import { Button } from "@/components/ui/button"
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
      <Button
        type="button"
        variant="ghost"
        size="icon-sm"
        className="absolute top-1.5 right-1.5"
        aria-label={shown ? "Hide value" : "Show value"}
        onClick={() => setShown((s) => !s)}
      >
        {shown ? <EyeOff /> : <Eye />}
      </Button>
    </div>
  )
}
