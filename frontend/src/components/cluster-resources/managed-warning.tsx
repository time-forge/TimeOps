import { Link } from "@tanstack/react-router"
import { Icon } from "@/components/shared/icons"

/**
 * Shown before changing an object a TimeOps application deployed (label `timeops.io/app`): its next deploy puts back
 * the fields the application sets (fields added by hand stay).
 */
export function ManagedWarning({
  appId,
  appName,
  action = "edit",
}: {
  appId: string
  appName?: string | null
  action?: "edit" | "delete"
}) {
  return (
    // Spans only: it is also shown inside dialog descriptions (a <p>).
    <span className="flex gap-2 rounded-lg border border-warning/30 bg-warning/10 p-3 text-xs text-warning">
      <Icon name="warning" className="mt-0.5 size-4 shrink-0" />
      <span>
        Managed by application{" "}
        <Link to="/applications/$appId" params={{ appId }} className="font-semibold underline">
          {appName ?? "(open)"}
        </Link>
        .{" "}
        {action === "delete"
          ? "The application recreates it on its next deploy."
          : "Fields set by the application are restored on its next deploy; change them in the application instead."}
      </span>
    </span>
  )
}
