import { Icon } from "@/components/shared/icons"
import { Button } from "@/components/ui/button"
import { useCopy } from "@/hooks/use-copy"

const FILE_NAME = "timeops-recovery-codes.txt"

function download(codes: string[]) {
  const url = URL.createObjectURL(new Blob([`${codes.join("\n")}\n`], { type: "text/plain" }))
  const link = document.createElement("a")
  link.href = url
  link.download = FILE_NAME
  link.click()
  URL.revokeObjectURL(url)
}

/** New recovery codes, shown this once: TimeOps stores only their hashes. */
export function RecoveryCodesView({ codes, onDone }: { codes: string[]; onDone: () => void }) {
  const { copied, copy } = useCopy()
  return (
    <div className="space-y-5">
      <p className="text-sm">
        Save these codes now, for example in your password manager.{" "}
        <span className="font-semibold">They are not shown again.</span> If you lose your phone,
        each one signs you in once instead of the app.
      </p>
      <ul
        aria-label="Recovery codes"
        className="grid gap-x-6 gap-y-2 rounded-lg border bg-muted/40 p-4 font-mono text-sm select-all sm:grid-cols-2"
      >
        {codes.map((code) => (
          <li key={code}>{code}</li>
        ))}
      </ul>
      <div className="flex flex-wrap justify-end gap-2">
        <Button variant="outline" onClick={() => copy(codes.join("\n"))}>
          <Icon name={copied ? "copied" : "copy"} />
          {copied ? "Copied" : "Copy"}
        </Button>
        <Button variant="outline" onClick={() => download(codes)}>
          <Icon name="download" />
          Download
        </Button>
        <Button onClick={onDone}>I have saved them</Button>
      </div>
    </div>
  )
}
