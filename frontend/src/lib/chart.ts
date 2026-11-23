/** An http(s) URL as given, or undefined: chart metadata comes from any repository and may hold other schemes. */
export const httpUrl = (url?: string | null) =>
  url && /^https?:\/\//i.test(url.trim()) ? url.trim() : undefined

/** Chart icons load from the chart's own host; only https (no mixed content), never `data:` or other schemes. */
export const chartIconUrl = (url?: string | null) =>
  url && /^https:\/\//i.test(url.trim()) ? url.trim() : undefined

/** A repository URL as the Api returns it (no trailing slash), so typed and listed URLs compare equal. */
export const normalizeRepoUrl = (url: string) => url.trim().replace(/\/+$/, "")
