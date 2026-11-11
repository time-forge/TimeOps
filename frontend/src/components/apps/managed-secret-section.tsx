import { Link } from "@tanstack/react-router"

import type { WorkspaceSecret } from "@/@types/models"
import { Checkbox } from "@/components/ui/checkbox"
import { Field, FieldDescription, FieldError, FieldLabel } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { MANAGED_SECRET_NAME_MAX, managedSecretDefault } from "@/lib/app-form"

/**
 * The managed Secret: TimeOps renders one `kind: Secret` in the application's namespace with one key per chosen
 * workspace secret (key = secret name). Charts read it through their `existingSecret`-style value; YAML workloads with
 * `envFrom` / `secretKeyRef`.
 */
export function ManagedSecretSection({
  secrets,
  appName,
  managedName,
  keys,
  onKeysChange,
  nameInput,
  nameError,
  keysError,
}: {
  secrets: WorkspaceSecret[]
  appName: string
  /** The name field's current value (watched). */
  managedName: string
  keys: string[]
  onKeysChange: (keys: string[]) => void
  nameInput: React.ComponentProps<"input">
  nameError?: { message?: string }
  keysError?: { message?: string }
}) {
  const toggle = (name: string, checked: boolean) =>
    onKeysChange(checked ? [...keys, name].sort() : keys.filter((k) => k !== name))
  const secretName = managedName.trim() || managedSecretDefault(appName)

  return (
    <Field data-invalid={Boolean(nameError || keysError)}>
      <FieldLabel>Managed Secret (optional)</FieldLabel>
      <FieldDescription className="text-xs">
        TimeOps renders a Secret holding the chosen workspace secrets, one key per name, and keeps
        it in sync on every apply.
      </FieldDescription>
      {secrets.length === 0 ? (
        <p className="text-xs text-muted-foreground">
          No workspace secrets yet.{" "}
          <Link to="/secrets" className="text-info hover:underline">
            Create one
          </Link>
          .
        </p>
      ) : (
        <div className="grid gap-3 md:grid-cols-[1fr_16rem]">
          <ul className="max-h-40 divide-y overflow-y-auto rounded-lg border">
            {secrets.map((s) => (
              <li key={s.id} className="flex items-center gap-2.5 px-3 py-1.5 text-xs">
                <Checkbox
                  id={`managed-${s.id}`}
                  checked={keys.includes(s.name)}
                  onCheckedChange={(checked) => toggle(s.name, Boolean(checked))}
                />
                <label htmlFor={`managed-${s.id}`} className="flex-1 cursor-pointer font-mono">
                  {s.name}
                </label>
              </li>
            ))}
          </ul>
          <div className="space-y-1.5">
            <FieldLabel htmlFor="app-managed-secret" className="text-xs">
              Secret name
            </FieldLabel>
            <Input
              id="app-managed-secret"
              placeholder={managedSecretDefault(appName)}
              maxLength={MANAGED_SECRET_NAME_MAX}
              aria-invalid={Boolean(nameError)}
              {...nameInput}
            />
          </div>
        </div>
      )}
      {keys.length > 0 && (
        <FieldDescription className="text-xs">
          With{" "}
          <code className="font-mono">envFrom: [{`{ secretRef: { name: ${secretName} } }`}]</code>{" "}
          every key becomes an environment variable of the same name ({keys[0]}=…); a chart takes
          the name through its <code className="font-mono">existingSecret</code>-style value.
        </FieldDescription>
      )}
      <FieldError errors={[nameError, keysError]} />
    </Field>
  )
}
