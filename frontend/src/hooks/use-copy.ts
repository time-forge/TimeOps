import { useEffect, useRef, useState } from "react"
import { toast } from "sonner"

/** How long the "copied" state (check icon) shows. */
const COPIED_MS = 1500
const UNAVAILABLE = "Copy is not available in this browser. Select the text and copy it instead."

/**
 * The Clipboard API exists only in a secure context (HTTPS or localhost). On plain http (a server installed with
 * deploy/docker/install.sh, opened by IP) copy through a hidden textarea and `execCommand("copy")`: deprecated but
 * still supported by every major browser, and allowed during the click that calls it.
 */
function copyWithTextarea(text: string): boolean {
  const area = document.createElement("textarea")
  area.value = text
  area.setAttribute("readonly", "")
  area.style.position = "fixed"
  area.style.top = "0"
  area.style.left = "0"
  area.style.opacity = "0"
  // Inside an open dialog, focus may only move within it: append there so the selection is not taken away.
  const host =
    (document.activeElement?.closest("[role=dialog]") as HTMLElement | null) ?? document.body
  host.appendChild(area)
  const previous = document.activeElement as HTMLElement | null
  area.focus()
  area.select()
  let copied: boolean
  try {
    copied = document.execCommand("copy")
  } catch {
    copied = false
  }
  area.remove()
  previous?.focus()
  return copied
}

/**
 * Copies text to the clipboard; `copied` is true for a moment after a copy. Uses the Clipboard API, else (plain http)
 * a textarea copy; when both fail a toast says so instead of a silent failure.
 */
export function useCopy() {
  const [copied, setCopied] = useState(false)
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined)
  useEffect(() => () => clearTimeout(timer.current), [])

  /** `onCopied` runs after a successful copy (e.g. a toast with the next step). */
  const copy = (text: string, onCopied?: () => void) => {
    const done = () => {
      setCopied(true)
      clearTimeout(timer.current)
      timer.current = setTimeout(() => setCopied(false), COPIED_MS)
      onCopied?.()
    }
    const fallback = () => (copyWithTextarea(text) ? done() : toast.error(UNAVAILABLE))
    if (!navigator.clipboard) {
      fallback()
      return
    }
    navigator.clipboard.writeText(text).then(done, fallback)
  }

  return { copied, copy }
}
