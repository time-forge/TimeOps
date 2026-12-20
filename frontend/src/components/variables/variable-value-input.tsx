import { Textarea } from "@/components/ui/textarea"
import { cn } from "@/lib/utils"

/** A variable value: multi-line, shown as typed (not secret). Never trimmed: the Api stores it byte for byte. */
export function VariableValueInput({ className, ...props }: React.ComponentProps<"textarea">) {
  return (
    <Textarea
      rows={2}
      spellCheck={false}
      autoComplete="off"
      autoCorrect="off"
      autoCapitalize="off"
      className={cn("max-h-48 min-h-16 font-mono text-xs", className)}
      {...props}
    />
  )
}
