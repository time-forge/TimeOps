import { useState } from "react"
import { Check, Copy } from "lucide-react"

import { Button } from "@/components/ui/button"
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip"

const HEAD = 12
const TAIL = 6
const COPIED_MS = 1500

/**
 * A key fingerprint ("SHA256:…"): public, so never hidden, but shortened to keep cards readable. Hover shows the
 * full value; Copy puts it on the clipboard to compare with `ssh-keyscan` or the provider's console.
 */
export function Fingerprint({ value }: { value: string }) {
  const [copied, setCopied] = useState(false)
  const short =
    value.length > HEAD + TAIL + 1 ? `${value.slice(0, HEAD)}…${value.slice(-TAIL)}` : value

  const copy = () =>
    void navigator.clipboard.writeText(value).then(() => {
      setCopied(true)
      setTimeout(() => setCopied(false), COPIED_MS)
    })

  return (
    <span className="inline-flex items-center gap-1">
      <Tooltip>
        <TooltipTrigger render={<span className="cursor-default font-mono text-[11px]" />}>
          {short}
        </TooltipTrigger>
        <TooltipContent className="max-w-none font-mono">{value}</TooltipContent>
      </Tooltip>
      <Button
        type="button"
        variant="ghost"
        size="icon-xs"
        aria-label={copied ? "Copied" : "Copy fingerprint"}
        onClick={copy}
      >
        {copied ? <Check className="text-success" /> : <Copy />}
      </Button>
    </span>
  )
}
