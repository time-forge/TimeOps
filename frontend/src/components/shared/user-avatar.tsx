import { hexBadgeStyle, hexOf } from "@/lib/color"
import { cn } from "@/lib/utils"

/** A disc with the first letter of the email. Its colour comes from the user's id: the same on every page and device. */
export function UserAvatar({
  user,
  className,
}: {
  user: { id: string; email: string }
  className?: string
}) {
  return (
    <span
      aria-hidden
      className={cn(
        "flex size-8 shrink-0 items-center justify-center rounded-full border text-sm font-semibold uppercase select-none",
        className
      )}
      style={hexBadgeStyle(hexOf(user.id))}
    >
      {user.email.charAt(0)}
    </span>
  )
}
