import { useState } from "react"
import { Link } from "@tanstack/react-router"

import type { WorkspaceSecret } from "@/@types/models"
import { VariableGroupSelect } from "@/components/apps/variable-group-select"
import { Icon } from "@/components/shared/icons"
import { IconButton } from "@/components/shared/icon-button"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog"
import { Field, FieldDescription, FieldLabel } from "@/components/ui/field"
import { InputGroup, InputGroupAddon, InputGroupInput } from "@/components/ui/input-group"
import type { VariableGroupBinding } from "@/lib/variable-group"
import { secretReference } from "@/lib/secret-name"

/**
 * "Insert secret": a dialog that inserts `${{ secrets.NAME }}`. It is where the application's variable group is picked
 * (`groups`): the list shows the secrets that group and `default` resolve, so a reference always names a secret the
 * application can read. `button` (default): a labelled button, for an editor's toolbar. `icon`: an icon button, next
 * to a field with its other icon actions (show, copy).
 */
export function SecretPicker({
  secrets,
  onInsert,
  disabled,
  variant = "button",
  groups,
}: {
  /** The secrets the attached groups resolve (one per name). */
  secrets: WorkspaceSecret[]
  onInsert: (reference: string) => void
  disabled?: boolean
  variant?: "button" | "icon"
  groups?: VariableGroupBinding
}) {
  const [open, setOpen] = useState(false)
  const [query, setQuery] = useState("")
  const groupName = new Map((groups?.groups ?? []).map((g) => [g.id, g.name]))
  const needle = query.trim().toLowerCase()
  const shown = needle
    ? secrets.filter(
        (s) =>
          s.name.toLowerCase().includes(needle) ||
          (s.description ?? "").toLowerCase().includes(needle)
      )
    : secrets
  const attached = (groups?.value ?? []).map((id) => groupName.get(id) ?? id)

  const close = (next: boolean) => {
    setOpen(next)
    if (!next) setQuery("")
  }
  const insert = (secret: WorkspaceSecret) => {
    onInsert(secretReference(secret.name))
    close(false)
  }

  return (
    <>
      {variant === "icon" ? (
        <IconButton
          icon="secret"
          label="Insert secret"
          disabled={disabled}
          onClick={() => setOpen(true)}
        />
      ) : (
        <Button
          type="button"
          variant="outline"
          size="sm"
          disabled={disabled}
          onClick={() => setOpen(true)}
        >
          <Icon name="secret" data-icon="inline-start" />
          Insert secret
        </Button>
      )}
      <Dialog open={open} onOpenChange={close}>
        {/* Fixed height: the list scrolls inside, however many secrets there are. */}
        <DialogContent className="flex h-[min(36rem,85vh)] flex-col gap-4 sm:max-w-lg">
          <DialogHeader>
            <DialogTitle>Insert secret</DialogTitle>
            <DialogDescription>
              Inserted as <code className="font-mono">{secretReference("NAME")}</code>; the value is
              resolved on every run, never stored in the application.
            </DialogDescription>
          </DialogHeader>

          {groups && (
            <Field>
              <FieldLabel>Variable group of this application</FieldLabel>
              {groups.onChange ? (
                <VariableGroupSelect
                  groups={groups.groups}
                  workspaceId={groups.workspaceId}
                  value={groups.value}
                  onChange={groups.onChange}
                />
              ) : (
                <p className="font-mono text-sm">{attached.join(" → ")}</p>
              )}
              <FieldDescription className="text-xs">
                {groups.onChange
                  ? "One group for every variable and secret of this application, on top of default (the group wins for a name both hold)."
                  : "Saved with several groups: when several hold a name, the last one wins. Change them in the variable groups field."}
              </FieldDescription>
            </Field>
          )}

          <InputGroup>
            <InputGroupAddon>
              <Icon name="search" />
            </InputGroupAddon>
            <InputGroupInput
              placeholder="Search secrets..."
              value={query}
              onChange={(e) => setQuery(e.target.value)}
              autoFocus
            />
          </InputGroup>

          <div className="-mx-1 min-h-0 flex-1 overflow-y-auto px-1">
            {secrets.length === 0 ? (
              <div className="py-10 text-center text-sm text-muted-foreground">
                No secrets in {attached.length > 0 ? attached.join(" or ") : "this workspace"} yet.{" "}
                <Link to="/secrets" className="font-medium text-foreground hover:underline">
                  Create one
                </Link>
              </div>
            ) : shown.length === 0 ? (
              <div className="py-10 text-center text-sm text-muted-foreground">
                No secret matches &quot;{query.trim()}&quot;.
              </div>
            ) : (
              <ul className="space-y-0.5">
                {shown.map((s) => (
                  <li key={s.id}>
                    <Button
                      type="button"
                      variant="ghost"
                      className="h-auto! w-full justify-start gap-2 py-2 text-left"
                      onClick={() => insert(s)}
                    >
                      <span className="min-w-0 flex-1">
                        <span className="block truncate font-mono text-sm">{s.name}</span>
                        {s.description && (
                          <span className="block truncate text-xs font-normal text-muted-foreground">
                            {s.description}
                          </span>
                        )}
                      </span>
                      {groupName.has(s.groupId) && (
                        <ToneBadge tone="muted">{groupName.get(s.groupId)}</ToneBadge>
                      )}
                    </Button>
                  </li>
                ))}
              </ul>
            )}
          </div>
        </DialogContent>
      </Dialog>
    </>
  )
}
