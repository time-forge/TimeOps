import { useMemo } from "react"
import { yaml } from "@codemirror/lang-yaml"
import { linter, lintGutter, type Diagnostic } from "@codemirror/lint"
import CodeMirror, { type EditorView } from "@uiw/react-codemirror"

import { useThemeStore } from "@/store/theme"

export type YamlError = { message: string; line?: number | null }

/**
 * CodeMirror YAML editor. A server-side parse error with a line is marked in the gutter; errors without a line are
 * shown by the caller (the strict parser reports paths like `spec.steps[2].module.ufw.port`).
 */
export function YamlEditor({
  value,
  onChange,
  readOnly = false,
  error,
  onCreateEditor,
}: {
  value: string
  onChange?: (value: string) => void
  readOnly?: boolean
  error?: YamlError | null
  /** The CodeMirror view, e.g. to insert text at the cursor. */
  onCreateEditor?: (view: EditorView) => void
}) {
  const theme = useThemeStore((s) => s.theme)
  const extensions = useMemo(
    () => [
      yaml(),
      lintGutter(),
      linter(
        (view): Diagnostic[] => {
          if (!error?.line || error.line > view.state.doc.lines) return []
          const line = view.state.doc.line(error.line)
          return [{ from: line.from, to: line.to, severity: "error", message: error.message }]
        },
        { delay: 0 }
      ),
    ],
    [error]
  )

  return (
    <CodeMirror
      value={value}
      onChange={onChange}
      onCreateEditor={onCreateEditor}
      readOnly={readOnly}
      editable={!readOnly}
      extensions={extensions}
      theme={theme}
      height="100%"
      className="h-full overflow-hidden rounded-md border text-xs"
      basicSetup={{ foldGutter: true, highlightActiveLine: !readOnly }}
    />
  )
}
