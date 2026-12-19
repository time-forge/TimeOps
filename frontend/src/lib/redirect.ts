/** Stands for this origin while reading an address; never requested. */
const SELF = "http://self.invalid"

/**
 * Where to go after signing in. Only same-origin relative paths are followed ("/runs?x=1"); anything else
 * ("https://evil.com", "//evil.com", "/\\evil.com", non-strings) falls back to "/" so the login page cannot be used as
 * an open redirect. The address is read the way the browser reads it, not compared as text: the browser drops tabs and
 * line breaks ("/\t/evil.com" is "//evil.com") and resolves dot segments ("/.//evil.com" has the path "//evil.com").
 */
export function safeRedirect(value: unknown): string {
  if (typeof value !== "string" || !value.startsWith("/") || !URL.canParse(value, SELF)) return "/"
  const url = new URL(value, SELF)
  return url.origin === SELF && !url.pathname.startsWith("//") ? value : "/"
}
