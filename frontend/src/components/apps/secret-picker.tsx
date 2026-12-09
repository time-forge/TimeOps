import { Link } from "@tanstack/react-router"

import type { WorkspaceSecret } from "@/@types/models"
import { Icon } from "@/components/shared/icons"
import { IconButton } from "@/components/shared/icon-button"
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
import { secretReference } from "@/lib/secret-name"

/**
 * "Insert secret": a menu of the workspace's secrets that inserts `${{ secrets.NAME }}`. `button` (default): a labelled
 * button, for an editor's toolbar. `icon`: an icon button, next to a field with its other icon actions (show, copy).
 */
export function SecretPicker({
  secrets,
  onInsert,
  disabled,
  variant = "button",
}: {
  secrets: WorkspaceSecret[]
  onInsert: (reference: string) => void
  disabled?: boolean
  variant?: "button" | "icon"
}) {
  return (
    <DropdownMenu>
      {variant === "icon" ? (
        <DropdownMenuTrigger
          render={<IconButton icon="secret" label="Insert secret" disabled={disabled} />}
        />
      ) : (
        <DropdownMenuTrigger
          render={<Button type="button" variant="outline" size="sm" disabled={disabled} />}
        >
          <Icon name="secret" data-icon="inline-start" />
          Insert secret
        </DropdownMenuTrigger>
      )}
      <DropdownMenuContent align="end" className="max-h-80 w-72 overflow-y-auto">
        <DropdownMenuGroup>
          <DropdownMenuLabel className="text-xs text-muted-foreground">
            Inserted as {secretReference("NAME")}
          </DropdownMenuLabel>
        </DropdownMenuGroup>
        <DropdownMenuSeparator />
        {secrets.length === 0 ? (
          <DropdownMenuItem render={<Link to="/secrets" />}>
            No secrets yet: create one
          </DropdownMenuItem>
        ) : (
          secrets.map((s) => (
            <DropdownMenuItem key={s.id} onClick={() => onInsert(secretReference(s.name))}>
              <span className="font-mono text-xs">{s.name}</span>
              {s.description && (
                <span className="ml-auto max-w-32 truncate text-xs text-muted-foreground">
                  {s.description}
                </span>
              )}
            </DropdownMenuItem>
          ))
        )}
      </DropdownMenuContent>
    </DropdownMenu>
  )
}
