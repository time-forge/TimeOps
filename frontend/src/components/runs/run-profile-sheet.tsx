import { useEffect, useRef, useState } from "react"
import { useQueryClient } from "@tanstack/react-query"
import { useNavigate } from "@tanstack/react-router"
import { isAxiosError } from "axios"
import {
  AlertTriangle,
  FilePlus2,
  ListChecks,
  Play,
  Save,
  ScanSearch,
  Search,
  Trash2,
} from "lucide-react"
import { toast } from "sonner"

import type { ApiErrorResponse } from "@/@types/common"
import type { ProfileInput, ProfileSummary, ServerDetail, WorkspaceProfile } from "@/@types/models"
import { YamlEditor } from "@/components/runs/yaml-editor"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { Checkbox } from "@/components/ui/checkbox"
import { Field, FieldDescription, FieldError, FieldLabel } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Sheet, SheetContent, SheetDescription, SheetTitle } from "@/components/ui/sheet"
import { Spinner } from "@/components/ui/spinner"
import {
  profileQuery,
  templateQuery,
  useCreateProfile,
  useDeleteProfile,
  useGetProfiles,
  useGetTemplates,
  useUpdateProfile,
  useValidateProfile,
} from "@/hooks/api/use-profile"
import { useStartRun } from "@/hooks/api/use-run"
import { getErrorMessage } from "@/lib/api-response"
import { cn } from "@/lib/utils"

const INPUT_PREFIX = "inputs."
const VALIDATE_DEBOUNCE_MS = 400

type Source =
  | { kind: "template"; name: string }
  | { kind: "profile"; id: string; name: string; savedYaml: string }
  | { kind: "custom" }

/** What the Sheet opens with: a plan's snapshot, prefilled inputs (sensitive ones are asked again). */
export type RunProfileInitial = {
  yaml: string
  inputs?: Record<string, string>
  template?: string | null
}

/**
 * Pick a template or a workspace profile, edit its YAML, then Plan / Apply it on the server, Add it to the workspace or
 * Save the workspace profile. YAML holds no secrets: sensitive values are inputs entered here, never stored.
 */
export function RunProfileSheet({
  open,
  onOpenChange,
  workspaceId,
  server,
  initial,
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  workspaceId?: string
  server: ServerDetail
  initial?: RunProfileInitial
}) {
  return (
    <Sheet open={open} onOpenChange={onOpenChange}>
      <SheetContent
        side="right"
        className="w-full gap-0 p-0 data-[side=right]:w-full data-[side=right]:sm:max-w-6xl"
      >
        {/* Mounted only while open: each opening starts from `initial`. */}
        {open && (
          <SheetBody
            workspaceId={workspaceId}
            server={server}
            initial={initial}
            onClose={() => onOpenChange(false)}
          />
        )}
      </SheetContent>
    </Sheet>
  )
}

const supported = (
  p: Pick<ProfileSummary, "supportedOs" | "supportedArch">,
  server: ServerDetail
) =>
  (p.supportedOs.length === 0 ||
    p.supportedOs.some((os) => server.os?.toLowerCase().startsWith(os))) &&
  (p.supportedArch.length === 0 || (server.arch !== null && p.supportedArch.includes(server.arch)))

function useDebounced<T>(value: T, ms: number): T {
  const [debounced, setDebounced] = useState(value)
  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), ms)
    return () => clearTimeout(timer)
  }, [value, ms])
  return debounced
}

function SheetBody({
  workspaceId,
  server,
  initial,
  onClose,
}: {
  workspaceId?: string
  server: ServerDetail
  initial?: RunProfileInitial
  onClose: () => void
}) {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const [search, setSearch] = useState("")
  const debouncedSearch = useDebounced(search.trim(), VALIDATE_DEBOUNCE_MS)
  const { data: templates } = useGetTemplates(debouncedSearch || undefined)
  const { data: profiles } = useGetProfiles(workspaceId)
  const [source, setSource] = useState<Source | null>(
    initial
      ? initial.template
        ? { kind: "template", name: initial.template }
        : { kind: "custom" }
      : null
  )
  const [yaml, setYaml] = useState(initial?.yaml ?? "")
  const [values, setValues] = useState<Record<string, string>>(initial?.inputs ?? {})
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({})
  const [error, setError] = useState<string | null>(null)
  const [loading, setLoading] = useState(false)
  const [confirmDelete, setConfirmDelete] = useState(false)
  // YAML as last loaded or saved: switching away from edited text asks first.
  const [loadedYaml, setLoadedYaml] = useState(initial?.yaml ?? "")
  const [pendingPick, setPendingPick] = useState<(() => void) | null>(null)
  // Only the latest pick may fill the editor (a slower earlier fetch is ignored).
  const pickSeq = useRef(0)

  const debouncedYaml = useDebounced(yaml, VALIDATE_DEBOUNCE_MS)
  const validation = useValidateProfile(workspaceId, debouncedYaml || undefined)
  const checked = validation.data
  const upToDate = debouncedYaml === yaml && !validation.isFetching
  const valid = Boolean(checked?.valid) && upToDate

  const start = useStartRun(workspaceId)
  const create = useCreateProfile(workspaceId)
  const update = useUpdateProfile(workspaceId)
  const remove = useDeleteProfile(workspaceId)
  const busy = start.isPending || create.isPending || update.isPending || loading

  const term = search.trim().toLowerCase()
  const myProfiles = (profiles ?? []).filter(
    (p) =>
      !term || p.name.toLowerCase().includes(term) || p.description.toLowerCase().includes(term)
  )
  const dirty = source?.kind === "profile" && yaml !== source.savedYaml

  const load = async (fetch: () => Promise<{ source: Source; yaml: string }>) => {
    const seq = ++pickSeq.current
    setLoading(true)
    setError(null)
    setFieldErrors({})
    try {
      const loaded = await fetch()
      if (seq !== pickSeq.current) return
      setYaml(loaded.yaml)
      setLoadedYaml(loaded.yaml)
      setSource(loaded.source)
      setValues({})
    } catch (err) {
      if (seq === pickSeq.current) setError(getErrorMessage(err))
    } finally {
      if (seq === pickSeq.current) setLoading(false)
    }
  }

  /** Runs `pick` now, or after confirming when the editor holds unsaved edits. */
  const guarded = (pick: () => void) => {
    if (yaml !== loadedYaml) setPendingPick(() => pick)
    else pick()
  }

  const pickTemplate = (t: ProfileSummary) =>
    load(async () => ({
      source: { kind: "template", name: t.name },
      yaml: (await queryClient.fetchQuery(templateQuery(t.name))).yaml,
    }))

  const pickProfile = (p: WorkspaceProfile) =>
    load(async () => {
      const detail = await queryClient.fetchQuery(profileQuery(workspaceId!, p.id))
      return {
        source: { kind: "profile", id: p.id, name: p.name, savedYaml: detail.yaml },
        yaml: detail.yaml,
      }
    })

  const showError = (err: unknown) => {
    const details = isAxiosError<ApiErrorResponse>(err) ? err.response?.data?.error?.details : null
    const shown = new Set(checked?.inputs.map((input) => input.name) ?? [])
    const inputs = details
      ? Object.entries(details).filter(
          ([k]) => k.startsWith(INPUT_PREFIX) && shown.has(k.slice(INPUT_PREFIX.length))
        )
      : []
    // Only errors of inputs on screen go under their field; anything else is shown above the editor.
    if (inputs.length > 0) {
      setFieldErrors(
        Object.fromEntries(inputs.map(([k, v]) => [k.slice(INPUT_PREFIX.length), v.join(" ")]))
      )
    } else {
      setError(getErrorMessage(err))
    }
  }

  const run = (checkMode: boolean) => {
    setError(null)
    setFieldErrors({})
    start.mutate(
      {
        serverId: server.id,
        request: {
          yaml,
          // Only the inputs this YAML declares (values typed for an input since removed would be rejected).
          inputs: Object.fromEntries(
            Object.entries(values).filter(([name]) => checked?.inputs.some((i) => i.name === name))
          ),
          checkMode,
          profileId: source?.kind === "profile" ? source.id : null,
          template: source?.kind === "template" ? source.name : null,
        },
      },
      {
        onSuccess: (started) => {
          onClose()
          void navigate({ to: "/runs/$runId", params: { runId: started.id } })
        },
        onError: showError,
      }
    )
  }

  const addToWorkspace = () => {
    setError(null)
    create.mutate(
      { yaml, sourceTemplate: source?.kind === "template" ? source.name : null },
      {
        onSuccess: (created) => {
          toast.success(`Added "${created.profile.name}" to this workspace.`)
          setSource({
            kind: "profile",
            id: created.profile.id,
            name: created.profile.name,
            savedYaml: created.yaml,
          })
          setLoadedYaml(created.yaml)
        },
        onError: showError,
      }
    )
  }

  const save = () => {
    if (source?.kind !== "profile") return
    setError(null)
    update.mutate(
      { profileId: source.id, yaml },
      {
        onSuccess: (saved) => {
          toast.success(`Saved "${saved.profile.name}".`)
          setSource({
            kind: "profile",
            id: saved.profile.id,
            name: saved.profile.name,
            savedYaml: saved.yaml,
          })
          setLoadedYaml(saved.yaml)
        },
        onError: showError,
      }
    )
  }

  const confirmRemove = () => {
    if (source?.kind !== "profile") return
    remove.mutate(source.id, {
      onSuccess: () => {
        setConfirmDelete(false)
        setSource(null)
        setYaml("")
        setLoadedYaml("")
      },
    })
  }

  return (
    <>
      <div className="flex h-14 shrink-0 items-center gap-2.5 border-b px-6">
        <div className="flex size-8 items-center justify-center rounded-lg border border-primary/20 bg-primary/10 text-primary">
          <ListChecks className="size-4" />
        </div>
        <div>
          <SheetTitle className="text-sm font-semibold">Run a profile</SheetTitle>
          <SheetDescription className="text-[11px]">
            On <span className="font-mono">{server.name}</span> ({server.os ?? "unknown OS"},{" "}
            {server.arch ?? "?"})
          </SheetDescription>
        </div>
      </div>

      <div className="grid min-h-0 flex-1 grid-cols-1 md:grid-cols-[16rem_1fr]">
        <aside className="flex min-h-0 flex-col border-b md:border-r md:border-b-0">
          <div className="relative p-3">
            <Search className="absolute top-1/2 left-5 size-3.5 -translate-y-1/2 text-muted-foreground" />
            <Input
              placeholder="Search profiles"
              className="pl-7 text-xs"
              value={search}
              onChange={(e) => setSearch(e.target.value)}
            />
          </div>
          <div className="min-h-0 flex-1 space-y-4 overflow-y-auto px-3 pb-3 text-xs">
            <ProfileList
              title="My profiles"
              empty="None yet: add a template to this workspace."
              items={myProfiles}
              isSelected={(p) => source?.kind === "profile" && source.id === p.id}
              server={server}
              onPick={(p) => guarded(() => void pickProfile(p))}
            />
            <ProfileList
              title="Templates"
              empty="No template matches."
              items={templates ?? []}
              isSelected={(t) => source?.kind === "template" && source.name === t.name}
              server={server}
              onPick={(t) => guarded(() => void pickTemplate(t))}
            />
          </div>
        </aside>

        <section className="flex min-h-0 flex-col gap-3 overflow-y-auto p-4 text-xs">
          {error && (
            <div
              role="alert"
              className="flex items-start gap-2 rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-destructive"
            >
              <AlertTriangle className="mt-0.5 size-4 shrink-0" />
              <span className="whitespace-pre-wrap">{error}</span>
            </div>
          )}

          {!source && !yaml ? (
            <div className="flex flex-1 items-center justify-center text-muted-foreground">
              {loading ? <Spinner /> : "Choose a template or one of your profiles."}
            </div>
          ) : (
            <>
              <div className="flex flex-wrap items-center justify-between gap-2">
                <div className="flex items-center gap-2">
                  <span className="font-mono font-semibold">
                    {checked?.name ??
                      (source && source.kind !== "custom" ? source.name : "profile")}
                  </span>
                  <Badge variant="secondary" className="text-[10px]">
                    {source?.kind === "profile"
                      ? "workspace"
                      : source?.kind === "template"
                        ? "template"
                        : "edited"}
                  </Badge>
                  {dirty && <span className="text-warning">unsaved changes</span>}
                </div>
                <span className="text-[11px] text-muted-foreground">
                  Do not put secrets in YAML — use a sensitive input.
                </span>
              </div>

              <div className="h-[45vh] min-h-64">
                <YamlEditor
                  value={yaml}
                  onChange={setYaml}
                  error={
                    checked && !checked.valid
                      ? { message: checked.error ?? "", line: checked.line }
                      : null
                  }
                />
              </div>
              {checked && !checked.valid && upToDate && (
                <p className="font-mono text-[11px] whitespace-pre-wrap text-destructive">
                  {checked.error}
                </p>
              )}

              {valid &&
                checked!.inputs.map((input) => (
                  <InputField
                    key={input.name}
                    input={input}
                    value={values[input.name] ?? ""}
                    error={fieldErrors[input.name]}
                    onChange={(value) => setValues((v) => ({ ...v, [input.name]: value }))}
                  />
                ))}
            </>
          )}
        </section>
      </div>

      <div className="flex shrink-0 flex-wrap items-center justify-between gap-2.5 border-t bg-muted/50 px-6 py-4">
        <div className="flex gap-2">
          <Button variant="outline" disabled={!valid || busy} onClick={addToWorkspace}>
            {create.isPending ? (
              <Spinner data-icon="inline-start" />
            ) : (
              <FilePlus2 data-icon="inline-start" />
            )}
            Add to workspace
          </Button>
          {source?.kind === "profile" && (
            <>
              <Button variant="outline" disabled={!dirty || !valid || busy} onClick={save}>
                {update.isPending ? (
                  <Spinner data-icon="inline-start" />
                ) : (
                  <Save data-icon="inline-start" />
                )}
                Save
              </Button>
              <Button variant="ghost" disabled={busy} onClick={() => setConfirmDelete(true)}>
                <Trash2 data-icon="inline-start" />
                Delete
              </Button>
            </>
          )}
        </div>
        <div className="flex gap-2.5">
          <Button variant="outline" size="lg" disabled={!valid || busy} onClick={() => run(false)}>
            {start.isPending && !start.variables?.request.checkMode ? (
              <Spinner data-icon="inline-start" />
            ) : (
              <Play data-icon="inline-start" />
            )}
            Apply now
          </Button>
          <Button size="lg" disabled={!valid || busy} onClick={() => run(true)}>
            {start.isPending && start.variables?.request.checkMode ? (
              <Spinner data-icon="inline-start" />
            ) : (
              <ScanSearch data-icon="inline-start" />
            )}
            Plan
          </Button>
        </div>
      </div>

      <ConfirmDialog
        open={pendingPick !== null}
        onOpenChange={(next) => !next && setPendingPick(null)}
        destructive
        title="Discard changes?"
        description="The YAML in the editor has changes that are not saved. Open the other profile anyway?"
        confirmLabel="Discard changes"
        onConfirm={() => {
          const pick = pendingPick
          setPendingPick(null)
          pick?.()
        }}
      />
      {source?.kind === "profile" && (
        <ConfirmDialog
          open={confirmDelete}
          onOpenChange={setConfirmDelete}
          destructive
          title="Delete profile"
          description="The profile is removed from this workspace. Runs keep the YAML they executed."
          confirmLabel="Delete profile"
          pendingLabel="Deleting…"
          confirmText={source.name}
          isPending={remove.isPending}
          onConfirm={confirmRemove}
        />
      )}
    </>
  )
}

function ProfileList<
  T extends Pick<ProfileSummary, "name" | "description" | "supportedOs" | "supportedArch">,
>({
  title,
  empty,
  items,
  isSelected,
  server,
  onPick,
}: {
  title: string
  empty: string
  items: T[]
  isSelected: (item: T) => boolean
  server: ServerDetail
  onPick: (item: T) => void
}) {
  return (
    <div className="space-y-1">
      <h4 className="px-1 text-[10px] font-semibold tracking-wide text-muted-foreground uppercase">
        {title}
      </h4>
      {items.length === 0 && <p className="px-1 text-muted-foreground">{empty}</p>}
      {items.map((item) => {
        const ok = supported(item, server)
        return (
          <button
            key={item.name}
            type="button"
            onClick={() => onPick(item)}
            className={cn(
              "w-full rounded-md px-2 py-1.5 text-left hover:bg-muted",
              isSelected(item) && "bg-muted",
              !ok && "opacity-60"
            )}
          >
            <span className="block truncate font-mono font-medium">{item.name}</span>
            <span className="line-clamp-2 text-[11px] text-muted-foreground">
              {"parseError" in item && item.parseError
                ? "Needs fixing: no longer valid in this version."
                : ok
                  ? item.description
                  : "Not for this server's OS or architecture."}
            </span>
          </button>
        )
      })}
    </div>
  )
}

function InputField({
  input,
  value,
  error,
  onChange,
}: {
  input: ProfileInput
  value: string
  error?: string
  onChange: (value: string) => void
}) {
  const id = `input-${input.name}`
  if (input.type === "bool") {
    return (
      <Field orientation="horizontal">
        <Checkbox
          id={id}
          checked={(value || input.default) === "true"}
          onCheckedChange={(c) => onChange(c ? "true" : "false")}
        />
        <FieldLabel htmlFor={id} className="font-mono font-normal">
          {input.name}
        </FieldLabel>
      </Field>
    )
  }
  return (
    <Field data-invalid={Boolean(error)}>
      <FieldLabel htmlFor={id} className="font-mono">
        {input.name}
        {input.required && <span className="text-destructive">*</span>}
        {input.sensitive && (
          <Badge variant="outline" className="text-[10px]">
            sensitive
          </Badge>
        )}
      </FieldLabel>
      <Input
        id={id}
        type={input.sensitive ? "password" : input.type === "int" ? "number" : "text"}
        autoComplete="off"
        className="font-mono"
        placeholder={input.default ?? ""}
        value={value}
        aria-invalid={Boolean(error)}
        onChange={(e) => onChange(e.target.value)}
      />
      {input.description && (
        <FieldDescription className="text-xs">{input.description}</FieldDescription>
      )}
      {error && <FieldError>{error}</FieldError>}
    </Field>
  )
}
