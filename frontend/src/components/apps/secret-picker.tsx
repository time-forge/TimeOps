import { Link } from "@tanstack/react-router"
import { KeyRound } from "lucide-react"

import type { WorkspaceSecret } from "@/@types/models"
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

/** "Insert secret": puts `${{ secrets.NAME }}` at the editor's cursor. */
export function SecretPicker({
  secrets,
  onInsert,
  disabled,
}: {
  secrets: WorkspaceSecret[]
  onInsert: (reference: string) => void
  disabled?: boolean
}) {
  return (
    <DropdownMenu>
      <DropdownMenuTrigger
        render={<Button type="button" variant="outline" size="sm" disabled={disabled} />}
      >
        <KeyRound data-icon="inline-start" />
        Insert secret
      </DropdownMenuTrigger>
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
                <span className="ml-auto max-w-32 truncate text-[11px] text-muted-foreground">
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
