import ReactMarkdown, { type Components } from "react-markdown"
import remarkGfm from "remark-gfm"

import { cn } from "@/lib/utils"

/** Links only to http(s): a README from any chart must not reach `javascript:` or `data:` URLs. */
const safeUrl = (url?: string) => (url && /^https?:\/\//i.test(url) ? url : undefined)

/** Images only over https (no mixed content; plain-http hosts never see the viewer). */
const safeImageUrl = (url?: string) => (url && /^https:\/\//i.test(url) ? url : undefined)

const components: Components = {
  h1: ({ children }) => (
    <h1 className="mt-6 mb-3 border-b pb-2 text-xl font-bold first:mt-0">{children}</h1>
  ),
  h2: ({ children }) => (
    <h2 className="mt-6 mb-3 border-b pb-1.5 text-lg font-semibold">{children}</h2>
  ),
  h3: ({ children }) => <h3 className="mt-5 mb-2 text-base font-semibold">{children}</h3>,
  h4: ({ children }) => <h4 className="mt-4 mb-2 text-sm font-semibold">{children}</h4>,
  p: ({ children }) => <p className="my-3 leading-relaxed">{children}</p>,
  a: ({ href, children }) => {
    const url = safeUrl(href)
    return url ? (
      <a
        href={url}
        target="_blank"
        rel="noopener noreferrer"
        className="text-primary-text underline-offset-2 hover:underline"
      >
        {children}
      </a>
    ) : (
      <span>{children}</span>
    )
  },
  img: ({ src, alt }) => {
    const url = safeImageUrl(typeof src === "string" ? src : undefined)
    return url ? (
      <img
        src={url}
        alt={alt ?? ""}
        loading="lazy"
        referrerPolicy="no-referrer"
        className="inline max-w-full align-middle"
      />
    ) : null
  },
  ul: ({ children }) => <ul className="my-3 list-disc space-y-1 pl-6">{children}</ul>,
  ol: ({ children }) => <ol className="my-3 list-decimal space-y-1 pl-6">{children}</ol>,
  blockquote: ({ children }) => (
    <blockquote className="my-3 rounded-r-md border-l-2 border-border bg-muted/50 px-3 py-1 text-muted-foreground">
      {children}
    </blockquote>
  ),
  pre: ({ children }) => (
    <pre className="my-3 overflow-x-auto rounded-md border bg-muted/50 p-3 font-mono text-xs leading-relaxed">
      {children}
    </pre>
  ),
  code: ({ className, children }) => (
    <code
      className={cn(
        "rounded-md bg-muted/70 px-1 py-0.5 font-mono text-[0.85em] [pre_&]:bg-transparent [pre_&]:p-0",
        className
      )}
    >
      {children}
    </code>
  ),
  table: ({ children }) => (
    <div className="my-3 overflow-x-auto rounded-lg border">
      <table className="w-full text-xs">{children}</table>
    </div>
  ),
  th: ({ children }) => (
    <th className="border-b bg-muted/50 px-3 py-2 text-left font-semibold">{children}</th>
  ),
  td: ({ children }) => (
    <td className="border-b border-border/50 px-3 py-2 align-top">{children}</td>
  ),
  hr: () => <hr className="my-6 border-border" />,
}

/**
 * Markdown from outside TimeOps (a chart's README): GitHub flavour, raw HTML not rendered (react-markdown's default),
 * links limited to http(s), images to https, loaded without a referrer.
 */
export function Markdown({ text, className }: { text: string; className?: string }) {
  return (
    <div className={cn("text-sm text-foreground", className)}>
      <ReactMarkdown remarkPlugins={[remarkGfm]} components={components}>
        {text}
      </ReactMarkdown>
    </div>
  )
}
