import { useState } from "react"
import { Check, Copy } from "lucide-react"
import { toast } from "sonner"

import { Fingerprint } from "@/components/servers/fingerprint"
import { Button } from "@/components/ui/button"
import { Skeleton } from "@/components/ui/skeleton"
import { useGetWorkspaceSshKey } from "@/hooks/api/use-server"

const COPIED_MS = 1500

/** "TimeOps key": install the workspace's public key on the server with one command, then test. */
export function WorkspaceKeyPanel({ workspaceId }: { workspaceId?: string }) {
  const { data: key, isLoading } = useGetWorkspaceSshKey(workspaceId)
  const [copied, setCopied] = useState(false)

  const copy = () => {
    if (!key) return
    void navigator.clipboard.writeText(key.installCommand).then(() => {
      setCopied(true)
      toast.success("Command copied. Run it on the server.")
      setTimeout(() => setCopied(false), COPIED_MS)
    })
  }

  return (
    <div className="space-y-3 rounded-lg border bg-muted/40 p-3 text-xs">
      <ol className="space-y-1 text-muted-foreground">
        <li>
          <span className="font-medium text-foreground">1.</span> Copy the command below.
        </li>
        <li>
          <span className="font-medium text-foreground">2.</span> Run it on the server as the SSH
          user above (provider web console, or{" "}
          <code className="rounded bg-muted px-1">ssh user@host</code> with its password).
        </li>
        <li>
          <span className="font-medium text-foreground">3.</span> Click{" "}
          <strong className="text-foreground">Test connection</strong>.
        </li>
      </ol>
      {isLoading || !key ? (
        <Skeleton className="h-16 w-full" />
      ) : (
        <>
          <div className="flex items-start gap-2">
            <pre className="max-h-28 flex-1 overflow-auto rounded-md border bg-background p-2.5 font-mono text-[11px] break-all whitespace-pre-wrap text-muted-foreground">
              {key.installCommand}
            </pre>
            <Button
              type="button"
              variant="outline"
              size="icon-sm"
              aria-label="Copy command"
              onClick={copy}
            >
              {copied ? <Check className="text-success" /> : <Copy />}
            </Button>
          </div>
          <div className="flex items-center justify-between gap-3 text-[11px] text-muted-foreground">
            <span>Workspace key ({key.algorithm}) — the private key never leaves TimeOps.</span>
            <Fingerprint value={key.fingerprint} />
          </div>
        </>
      )}
    </div>
  )
}
