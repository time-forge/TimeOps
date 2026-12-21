import type { PipelineValidation } from "@/@types/models"
import { YamlEditor } from "@/components/runs/yaml-editor"
import { useValidatePipeline } from "@/hooks/api/use-pipeline"
import { useDebounced } from "@/hooks/use-debounced"

const CHECK_DELAY_MS = 400

/** The line of an error; `Line 4, column 2: …` already says it. */
const describe = ({ error, line }: PipelineValidation) =>
  line && !error?.startsWith("Line ") ? `Line ${line}: ${error}` : error

/** A pipeline file with the Api's checks under it while typing; `saveError` is what the last save answered. */
export function PipelineEditor({
  workspaceId,
  value,
  onChange,
  saveError,
}: {
  workspaceId?: string
  value: string
  onChange: (value: string) => void
  saveError?: string | null
}) {
  const checked = useDebounced(value, CHECK_DELAY_MS)
  const { data } = useValidatePipeline(workspaceId, checked)
  const invalid = checked === value && data && !data.valid ? data : null
  const message = saveError ?? (invalid ? describe(invalid) : null)

  return (
    <div className="flex min-h-0 flex-1 flex-col gap-2">
      <div className="min-h-80 flex-1 overflow-hidden rounded-lg border">
        <YamlEditor
          value={value}
          onChange={onChange}
          error={invalid ? { message: invalid.error ?? "", line: invalid.line } : null}
        />
      </div>
      {message ? (
        <p role="alert" className="text-xs whitespace-pre-wrap text-destructive">
          {message}
        </p>
      ) : (
        <p className="text-xs text-muted-foreground">
          Repositories, applications and the Docker host are written by name. The tag must contain{" "}
          <span className="font-mono">{"${{ run.number }}"}</span>, so no run overwrites the images
          of another.
        </p>
      )}
    </div>
  )
}
