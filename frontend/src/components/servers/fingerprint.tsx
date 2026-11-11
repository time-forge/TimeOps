import { IconButton } from "@/components/shared/icon-button"
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip"
import { useCopy } from "@/hooks/use-copy"

const HEAD = 12
const TAIL = 6

/**
 * A key fingerprint ("SHA256:…"): public, so never hidden, but shortened to keep cards readable. Hover shows the
 * full value; Copy puts it on the clipboard to compare with `ssh-keyscan` or the provider's console.
 */
export function Fingerprint({ value }: { value: string }) {
  const { copied, copy } = useCopy()
  const short =
    value.length > HEAD + TAIL + 1 ? `${value.slice(0, HEAD)}…${value.slice(-TAIL)}` : value

  return (
    <span className="inline-flex items-center gap-1">
      <Tooltip>
        <TooltipTrigger render={<span className="cursor-default font-mono text-[11px]" />}>
          {short}
        </TooltipTrigger>
        <TooltipContent className="max-w-none font-mono">{value}</TooltipContent>
      </Tooltip>
      <IconButton
        icon={copied ? "copied" : "copy"}
        label={copied ? "Copied" : "Copy fingerprint"}
        size="xs"
        iconClassName={copied ? "text-success" : undefined}
        onClick={() => copy(value)}
      />
    </span>
  )
}
