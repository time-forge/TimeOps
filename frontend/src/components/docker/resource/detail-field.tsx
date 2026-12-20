import type { ReactNode } from "react"

export function DetailList({ children }: { children: ReactNode }) {
  return <dl className="grid grid-cols-[8rem_1fr] gap-x-4 gap-y-2 text-xs">{children}</dl>
}

/** A label and its value; "—" when there is none (an old snapshot, a host that could not be read). */
export function DetailField({ label, children }: { label: string; children?: ReactNode }) {
  return (
    <>
      <dt className="text-muted-foreground">{label}</dt>
      <dd className="min-w-0 break-words text-foreground">{children ?? "—"}</dd>
    </>
  )
}

/** One value per line. */
export function DetailLines({
  label,
  lines,
}: {
  label: string
  lines: { key: string; content: ReactNode }[]
}) {
  return (
    <DetailField label={label}>
      {lines.length > 0 ? (
        <ul className="space-y-0.5 font-mono break-all">
          {lines.map((line) => (
            <li key={line.key}>{line.content}</li>
          ))}
        </ul>
      ) : undefined}
    </DetailField>
  )
}
