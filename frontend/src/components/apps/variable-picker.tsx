import { useState } from "react"
import { Link } from "@tanstack/react-router"

import type { WorkspaceVariable } from "@/@types/models"
import { Icon } from "@/components/shared/icons"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog"
import { InputGroup, InputGroupAddon, InputGroupInput } from "@/components/ui/input-group"
import { variableReference } from "@/lib/variable-name"

/**
 * "Insert variable": a dialog that inserts `${{ vars.NAME }}`, next to "Insert secret". It lists what the application's
 * groups resolve, with the value; the groups are picked where they are for secrets, so there is no group field here.
 */
export function VariablePicker({
  variables,
  onInsert,
  disabled,
}: {
  /** The variables the attached groups resolve (one per name). */
  variables: WorkspaceVariable[]
  onInsert: (reference: string) => void
  disabled?: boolean
}) {
  const [open, setOpen] = useState(false)
  const [query, setQuery] = useState("")
  const needle = query.trim().toLowerCase()
  const shown = variables.filter((v) =>
    [v.name, v.value, v.description ?? ""].some((text) => text.toLowerCase().includes(needle))
  )

  const close = (next: boolean) => {
    setOpen(next)
    if (!next) setQuery("")
  }
  const insert = (variable: WorkspaceVariable) => {
    onInsert(variableReference(variable.name))
    close(false)
  }

  return (
    <>
      <Button
        type="button"
        variant="outline"
        size="sm"
        disabled={disabled}
        onClick={() => setOpen(true)}
      >
        <Icon name="variable" data-icon="inline-start" />
        Insert variable
      </Button>
      <Dialog open={open} onOpenChange={close}>
        {/* Fixed height: the list scrolls inside, however many variables there are. */}
        <DialogContent className="flex h-[min(36rem,85vh)] flex-col gap-4 sm:max-w-lg">
          <DialogHeader>
            <DialogTitle>Insert variable</DialogTitle>
            <DialogDescription>
              Inserted as <code className="font-mono">{variableReference("NAME")}</code>; every run
              uses the variable&apos;s current value.
            </DialogDescription>
          </DialogHeader>

          <InputGroup>
            <InputGroupAddon>
              <Icon name="search" />
            </InputGroupAddon>
            <InputGroupInput
              placeholder="Search variables..."
              value={query}
              onChange={(e) => setQuery(e.target.value)}
              autoFocus
            />
          </InputGroup>

          <div className="-mx-1 min-h-0 flex-1 overflow-y-auto px-1">
            {variables.length === 0 ? (
              <div className="py-10 text-center text-sm text-muted-foreground">
                No variables in this application&apos;s groups yet.{" "}
                <Link to="/variables" className="font-medium text-foreground hover:underline">
                  Create one
                </Link>
              </div>
            ) : shown.length === 0 ? (
              <div className="py-10 text-center text-sm text-muted-foreground">
                No variable matches &quot;{query.trim()}&quot;.
              </div>
            ) : (
              <ul className="space-y-0.5">
                {shown.map((v) => (
                  <li key={v.id}>
                    <Button
                      type="button"
                      variant="ghost"
                      className="h-auto! w-full justify-start gap-2 py-2 text-left"
                      onClick={() => insert(v)}
                    >
                      <span className="min-w-0 flex-1">
                        <span className="block truncate font-mono text-sm">{v.name}</span>
                        <span className="block truncate font-mono text-xs font-normal text-subtle-foreground">
                          {v.value}
                        </span>
                        {v.description && (
                          <span className="block truncate text-xs font-normal text-muted-foreground">
                            {v.description}
                          </span>
                        )}
                      </span>
                      <ToneBadge tone="muted">{v.groupName}</ToneBadge>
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
