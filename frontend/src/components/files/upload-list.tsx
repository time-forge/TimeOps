import { Button } from "@/components/ui/button"
import { Progress } from "@/components/ui/progress"
import { IconButton } from "@/components/shared/icon-button"
import { Icon } from "@/components/shared/icons"
import { isActiveUpload, type FileUpload } from "@/hooks/use-file-uploads"
import { formatBytes, percent } from "@/lib/format"
import { joinPath } from "@/lib/server-file"

/** The uploads of this visit: progress, errors, cancel. Nothing when there are none. */
export function UploadList({
  uploads,
  onCancel,
  onClear,
}: {
  uploads: FileUpload[]
  onCancel: (id: string) => void
  onClear: () => void
}) {
  if (uploads.length === 0) return null
  const active = uploads.filter(isActiveUpload).length

  return (
    <section aria-label="Uploads" className="shrink-0 rounded-lg border bg-card">
      <div className="flex items-center justify-between gap-3 border-b px-4 py-2 text-xs">
        <span className="text-muted-foreground">
          {active > 0
            ? `Uploading, ${active} left. Keep this page open: leaving it cancels them.`
            : "Uploads finished."}
        </span>
        <Button variant="ghost" size="sm" disabled={active === uploads.length} onClick={onClear}>
          Clear finished
        </Button>
      </div>
      <ul className="max-h-40 divide-y overflow-auto">
        {uploads.map((upload) => (
          <li key={upload.id} className="flex items-center gap-3 px-4 py-2 text-xs">
            <span
              className="min-w-0 flex-1 truncate font-mono"
              title={joinPath(upload.directory, upload.name)}
            >
              {upload.name}
            </span>
            <UploadState upload={upload} />
            {isActiveUpload(upload) && (
              <IconButton
                icon="close"
                label={`Cancel ${upload.name}`}
                size="xs"
                onClick={() => onCancel(upload.id)}
              />
            )}
          </li>
        ))}
      </ul>
    </section>
  )
}

function UploadState({ upload }: { upload: FileUpload }) {
  switch (upload.status) {
    case "waiting":
      return <span className="text-muted-foreground">Waiting</span>
    case "uploading": {
      const done = percent(upload.sent, upload.size)
      return (
        <>
          <Progress value={done} aria-label={`${upload.name} upload`} className="w-32" />
          <span className="w-32 text-right text-muted-foreground tabular-nums">
            {/* All sent to TimeOps, which is still writing the rest to the server. */}
            {done >= 100 ? "Saving…" : `${formatBytes(upload.sent)} of ${formatBytes(upload.size)}`}
          </span>
        </>
      )
    }
    case "done":
      return (
        <span className="flex items-center gap-1.5 text-success">
          <Icon name="success" className="size-3.5" />
          {formatBytes(upload.size)}
        </span>
      )
    case "cancelled":
      return <span className="text-muted-foreground">Cancelled</span>
    case "failed":
      return <span className="text-destructive">{upload.error}</span>
  }
}
