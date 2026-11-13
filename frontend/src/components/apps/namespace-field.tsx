import {
  Combobox,
  ComboboxContent,
  ComboboxEmpty,
  ComboboxInput,
  ComboboxItem,
  ComboboxList,
} from "@/components/ui/combobox"
import { FieldDescription } from "@/components/ui/field"
import { useGetNamespaceNames } from "@/hooks/api/use-cluster-resource"
import { DNS_LABEL, SYSTEM_NAMESPACES } from "@/lib/app-form"

/**
 * Namespace of a new application: the cluster's namespaces as suggestions, or a new name ("Create …"), which the Api
 * creates on the first apply. Disabled until a cluster is chosen. Typing alone sets the value; picking is optional.
 */
export function NamespaceField({
  id,
  workspaceId,
  clusterId,
  value,
  onChange,
  invalid,
  readOnly,
}: {
  id: string
  workspaceId?: string
  clusterId: string
  value: string
  onChange: (value: string) => void
  invalid: boolean
  readOnly: boolean
}) {
  const { data: names, isLoading, isError } = useGetNamespaceNames(workspaceId, clusterId)
  const typed = value.trim()
  const exists = Boolean(names?.includes(typed))
  const isNew = typed.length > 0 && !exists && DNS_LABEL.test(typed)
  // The typed name is offered as an item of its own when the cluster does not have it yet.
  const items = [...(names ?? []), ...(isNew ? [typed] : [])]

  return (
    <>
      <Combobox
        items={items}
        value={typed || null}
        onValueChange={(v) => onChange((v as string | null) ?? "")}
        inputValue={value}
        onInputValueChange={onChange}
        disabled={!clusterId || readOnly}
      >
        <ComboboxInput
          id={id}
          className="w-full"
          placeholder={clusterId ? "Choose or type a new namespace" : "Choose a cluster first"}
          autoComplete="off"
          spellCheck={false}
          aria-invalid={invalid}
          showTrigger={!readOnly}
        />
        <ComboboxContent>
          <ComboboxEmpty>
            {isLoading
              ? "Loading namespaces…"
              : isError
                ? "Could not list namespaces; type a name."
                : "No namespace matches; use lowercase letters, digits and '-'."}
          </ComboboxEmpty>
          <ComboboxList>
            {(item: string) => (
              <ComboboxItem key={item} value={item}>
                {item === typed && isNew ? (
                  <span>
                    Create <span className="font-mono font-semibold">{item}</span>
                  </span>
                ) : (
                  <span className="font-mono">{item}</span>
                )}
              </ComboboxItem>
            )}
          </ComboboxList>
        </ComboboxContent>
      </Combobox>
      {!readOnly && clusterId && typed && (
        <FieldDescription className="text-xs">
          {SYSTEM_NAMESPACES.includes(typed) ? (
            <span className="text-warning">
              A system namespace: Kubernetes and k3s components run here. Prefer a namespace of its
              own.
            </span>
          ) : exists ? (
            "Existing namespace."
          ) : isNew && names ? (
            "New namespace: created on the first apply."
          ) : null}
        </FieldDescription>
      )}
    </>
  )
}
