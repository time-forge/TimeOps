import { useNavigate } from "@tanstack/react-router"
import { KeyRound, LogOut, ShieldCheck } from "lucide-react"

import { Icon } from "@/components/shared/icons"
import { UserAvatar } from "@/components/shared/user-avatar"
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
import { isSystemAdmin, useGetMe, useLogout } from "@/hooks/api/use-auth"
import { useWorkspaceRole } from "@/hooks/use-workspace-id"
import { roleLabel } from "@/lib/workspace-role"

/** Signed-in user (avatar, email, System admin or the role in the workspace), "Change password", "Two-factor authentication" and "Sign out". */
export function UserMenu() {
  const { data: me } = useGetMe()
  const workspaceRole = useWorkspaceRole()
  const role = isSystemAdmin(me) ? "System admin" : workspaceRole && roleLabel(workspaceRole)
  const logout = useLogout()
  const navigate = useNavigate()

  const signOut = () =>
    // Leave even if the call fails: the session is gone either way from the user's point of view.
    logout.mutate(undefined, { onSettled: () => void navigate({ to: "/login", replace: true }) })

  return (
    <DropdownMenu>
      <DropdownMenuTrigger
        render={
          <Button variant="ghost" aria-label="Account" className="h-auto gap-2.5 px-1.5 py-1" />
        }
      >
        {me ? <UserAvatar user={me} /> : <Icon name="account" />}
        {me && (
          <span className="hidden max-w-48 min-w-0 flex-col text-left leading-tight lg:flex">
            <span className="truncate text-sm font-semibold text-foreground">{me.email}</span>
            {role && (
              <span className="truncate text-xs font-normal text-muted-foreground">{role}</span>
            )}
          </span>
        )}
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end" className="w-60">
        <DropdownMenuGroup>
          <DropdownMenuLabel className="space-y-0.5">
            <div className="truncate text-sm font-medium text-foreground">{me?.email}</div>
            {role && <div className="text-xs font-normal text-muted-foreground">{role}</div>}
          </DropdownMenuLabel>
        </DropdownMenuGroup>
        <DropdownMenuSeparator />
        <DropdownMenuItem onClick={() => void navigate({ to: "/account/password" })}>
          <KeyRound />
          Change password
        </DropdownMenuItem>
        <DropdownMenuItem onClick={() => void navigate({ to: "/account/two-factor" })}>
          <ShieldCheck />
          Two-factor authentication
        </DropdownMenuItem>
        <DropdownMenuItem onClick={signOut} disabled={logout.isPending}>
          <LogOut />
          Sign out
        </DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
  )
}
