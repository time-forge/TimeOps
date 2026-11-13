import type { SourceTestResult } from "@/@types/models"
import { Icon } from "@/components/shared/icons"
import { errorHint, errorKindLabel, shortSha } from "@/lib/source-repository"

/** Outcome of "Test connection": the commit HEAD points to, or why it failed (git's message, credentials masked). */
export function SourceTestResultBox({ result }: { result: SourceTestResult }) {
  if (result.ok)
    return (
      <div
        role="status"
        className="flex items-start gap-2 rounded-lg border border-success/30 bg-success/10 p-3 text-xs text-success"
      >
        <Icon name="success" className="mt-0.5 size-4 shrink-0" />
        <div>
          Connected.{" "}
          {result.ref && <span className="font-mono">{result.ref.replace("refs/heads/", "")}</span>}{" "}
          is at <span className="font-mono">{result.sha && shortSha(result.sha)}</span>.
        </div>
      </div>
    )
  return (
    <div
      role="alert"
      className="flex items-start gap-2 rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
    >
      <Icon name="failure" className="mt-0.5 size-4 shrink-0" />
      <div className="min-w-0 space-y-1">
        <div className="font-semibold">{result.error && errorKindLabel(result.error.kind)}</div>
        {result.error && errorHint(result.error.kind) && (
          <p className="text-foreground/80">{errorHint(result.error.kind)}</p>
        )}
        <pre className="font-mono text-[11px] break-words whitespace-pre-wrap">
          {result.error?.message}
        </pre>
      </div>
    </div>
  )
}
