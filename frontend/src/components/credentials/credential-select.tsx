import { useState } from "react"

import type { Credential, CredentialKind } from "@/@types/models"
import { CredentialDialog } from "@/components/credentials/credential-dialog"
import { Icon } from "@/components/shared/icons"
import { Button } from "@/components/ui/button"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { useGetCredentialList } from "@/hooks/api/use-credential"
import { CREDENTIAL_KIND_LABEL } from "@/lib/credential"

/** Select value standing for "no credential" (Base UI items need a string). */
const NONE = "__none__"

/**
 * Picks a library credential of the given kinds, with "New credential" to create one in place (selected on save).
 * `noneLabel` adds a "no credential" choice (null).
 */
export function CredentialSelect({
  workspaceId,
  kinds,
  value,
  onChange,
  noneLabel,
  invalid,
  id,
}: {
  workspaceId?: string
  kinds: CredentialKind[]
  value: string | null
  onChange: (credentialId: string | null) => void
  noneLabel?: string
  invalid?: boolean
  id?: string
}) {
  const { data, isLoading } = useGetCredentialList(workspaceId)
  const [creating, setCreating] = useState(false)
  // Shown until the list refetch includes it, so the trigger never displays a bare id.
  const [created, setCreated] = useState<Credential | null>(null)
  const listed = data ?? []
  const all = created && !listed.some((c) => c.id === created.id) ? [...listed, created] : listed
  const credentials = all.filter((c) => kinds.includes(c.kind) && !c.isWorkspaceKey)
  const items = [
    ...(noneLabel ? [{ value: NONE, label: noneLabel }] : []),
    ...credentials.map((c) => ({
      value: c.id,
      label: `${c.name} · ${CREDENTIAL_KIND_LABEL[c.kind]}`,
    })),
  ]

  return (
    <div className="flex items-center gap-2">
      <Select
        items={items}
        value={value ?? (noneLabel ? NONE : null)}
        onValueChange={(v) => onChange(v === NONE || v == null ? null : v)}
      >
        <SelectTrigger
          id={id}
          className="min-w-0 flex-1"
          aria-invalid={invalid}
          aria-label="Credential"
        >
          <SelectValue placeholder={isLoading ? "Loading…" : "Choose a credential"} />
        </SelectTrigger>
        <SelectContent>
          {items.map((item) => (
            <SelectItem key={item.value} value={item.value}>
              {item.label}
            </SelectItem>
          ))}
        </SelectContent>
      </Select>
      <Button type="button" variant="outline" onClick={() => setCreating(true)}>
        <Icon name="add" data-icon="inline-start" />
        New
      </Button>
      {creating && (
        <CredentialDialog
          open
          credential={null}
          kinds={kinds}
          workspaceId={workspaceId}
          onOpenChange={(open) => !open && setCreating(false)}
          onSaved={(saved) => {
            setCreated(saved)
            onChange(saved.id)
          }}
        />
      )}
    </div>
  )
}
