import { useEffect, useState } from "react"

/** `value`, updated only after it stopped changing for `ms` milliseconds. */
export function useDebounced<T>(value: T, ms: number): T {
  const [debounced, setDebounced] = useState(value)
  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), ms)
    return () => clearTimeout(timer)
  }, [value, ms])
  return debounced
}

const SEARCH_DEBOUNCE_MS = 300

/**
 * A search box backed by a URL param: typing updates the box at once and calls `commit` (URL → Api query) once
 * typing pauses. When the URL value changes elsewhere (Reset, back button), the box follows it.
 */
export function useDebouncedSearch(urlValue: string | undefined, commit: (value?: string) => void) {
  const committed = urlValue ?? ""
  const [text, setText] = useState(committed)
  const [lastCommitted, setLastCommitted] = useState(committed)
  if (committed !== lastCommitted) {
    setLastCommitted(committed)
    setText(committed)
  }

  const debounced = useDebounced(text.trim(), SEARCH_DEBOUNCE_MS)
  useEffect(() => {
    if (debounced !== committed) commit(debounced || undefined)
    // eslint-disable-next-line react-hooks/exhaustive-deps -- only a settled value is committed
  }, [debounced])

  return [text, setText] as const
}
