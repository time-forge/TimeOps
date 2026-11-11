import { useNavigate } from "@tanstack/react-router"
import { LogOut } from "lucide-react"

import { Icon } from "@/components/shared/icons"

import { Button } from "@/components/ui/button"
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuGroup,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"
import { useGetMe, useLogout } from "@/hooks/api/use-auth"

/** Signed-in user (email, roles) and "Sign out". */
export function UserMenu() {
  const { data: me } = useGetMe()
  const logout = useLogout()
  const navigate = useNavigate()

  const signOut = () =>
    // Leave even if the call fails: the session is gone either way from the user's point of view.
    logout.mutate(undefined, { onSettled: () => void navigate({ to: "/login", replace: true }) })

  return (
    <DropdownMenu>
      <DropdownMenuTrigger render={<Button variant="ghost" size="icon-sm" aria-label="Account" />}>
        <Icon name="account" />
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end" className="w-60">
        <DropdownMenuGroup>
          <DropdownMenuLabel className="space-y-0.5">
            <div className="truncate text-sm font-medium text-foreground">{me?.email}</div>
            <div className="text-xs font-normal text-muted-foreground">{me?.roles.join(", ")}</div>
          </DropdownMenuLabel>
        </DropdownMenuGroup>
        <DropdownMenuSeparator />
        <DropdownMenuItem onClick={signOut} disabled={logout.isPending}>
          <LogOut />
          Sign out
        </DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
  )
}
