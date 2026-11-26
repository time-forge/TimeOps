import type { CreatedApiToken } from "@/@types/models"
import { Icon } from "@/components/shared/icons"
import { Button } from "@/components/ui/button"
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog"
import { Field, FieldDescription, FieldLabel } from "@/components/ui/field"
import {
  InputGroup,
  InputGroupAddon,
  InputGroupButton,
  InputGroupInput,
} from "@/components/ui/input-group"
import { useCopy } from "@/hooks/use-copy"
import { claudeCodeCommand, mcpUrl } from "@/lib/api-token"

function CopyField({
  id,
  label,
  value,
  description,
}: {
  id: string
  label: string
  value: string
  description?: string
}) {
  const { copied, copy } = useCopy()
  return (
    <Field>
      <FieldLabel htmlFor={id}>{label}</FieldLabel>
      <InputGroup>
        <InputGroupInput
          id={id}
          readOnly
          value={value}
          className="font-mono text-xs"
          onFocus={(e) => e.target.select()}
        />
        <InputGroupAddon align="inline-end">
          <InputGroupButton size="icon-xs" aria-label={`Copy ${label}`} onClick={() => copy(value)}>
            <Icon name={copied ? "copied" : "copy"} />
          </InputGroupButton>
        </InputGroupAddon>
      </InputGroup>
      {description && <FieldDescription className="text-xs">{description}</FieldDescription>}
    </Field>
  )
}

/** The new token's value, shown once, with ready-to-paste client settings. */
export function CreatedApiTokenDialog({
  created,
  onClose,
}: {
  created: CreatedApiToken | null
  onClose: () => void
}) {
  return (
    <Dialog open={created !== null} onOpenChange={(open) => !open && onClose()}>
      <DialogContent className="sm:max-w-xl">
        <DialogHeader>
          <DialogTitle>Access token {created?.token.name} created</DialogTitle>
          <DialogDescription>
            Copy the token now: you will not see it again. Anyone who has it can use TimeOps through
            MCP as you, within its workspaces and scopes.
          </DialogDescription>
        </DialogHeader>
        {created && (
          <div className="flex flex-col gap-4">
            <CopyField id="api-token-value" label="Token" value={created.value} />
            <CopyField
              id="api-token-claude-code"
              label="Claude Code"
              value={claudeCodeCommand(created.value)}
              description="Run in a terminal, then start a new Claude Code session."
            />
            <CopyField
              id="api-token-url"
              label="MCP URL"
              value={mcpUrl()}
              description='claude.ai connector: Authentication "No sign-in", request header Authorization = "Bearer <token>". The URL must be public HTTPS.'
            />
          </div>
        )}
        <DialogFooter>
          <Button type="button" onClick={onClose}>
            Done
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
