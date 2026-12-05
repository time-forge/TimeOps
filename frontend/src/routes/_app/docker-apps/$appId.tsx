import { useRef, useState } from "react"
import type { EditorView } from "@uiw/react-codemirror"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { ArrowLeft } from "lucide-react"

import type { DockerAppRunMode, DockerTemplate } from "@/@types/models"
import { SecretPicker } from "@/components/apps/secret-picker"
import { ContainerTable, DockerRunModeBadge } from "@/components/docker/docker-badges"
import { DockerSecretGroupField } from "@/components/docker/docker-secret-group-field"
import { YamlEditor } from "@/components/runs/yaml-editor"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { Icon } from "@/components/shared/icons"
import { IconButton } from "@/components/shared/icon-button"
import { RunStatusBadge, ToneBadge } from "@/components/shared/status"
import { TemplateInputsForm } from "@/components/docker/template-inputs-form"
import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import { Sheet, SheetContent, SheetDescription, SheetTitle } from "@/components/ui/sheet"
import { Spinner } from "@/components/ui/spinner"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import {
  useDeleteDockerApp,
  useGetDockerAppById,
  useGetDockerAppRunList,
  useGetDockerTemplateList,
  useRevealDockerTemplateValue,
  useRefreshDockerApp,
  useStartDockerAppRun,
  useUpdateDockerApp,
} from "@/hooks/api/use-docker"
import { useGetSecretList } from "@/hooks/api/use-secret"
import { useGetSecretGroupList } from "@/hooks/api/use-secret-group"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { resolvedSecrets } from "@/lib/secret-group"
import { secretReference } from "@/lib/secret-name"
import { templateProblems, type TemplateValues } from "@/lib/docker-template"
import { getErrorCode, getErrorDetails, getErrorMessage } from "@/lib/api-response"
import { formatAgo, formatDuration } from "@/lib/format"

export const Route = createFileRoute("/_app/docker-apps/$appId")({
  component: DockerAppPage,
})

const RUN_PAGE = 10

function DockerAppPage() {
  const { appId } = Route.useParams()
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const { data: app, isLoading, error } = useGetDockerAppById(workspaceId, appId)
  const { data: runs } = useGetDockerAppRunList(workspaceId, { appId, pageSize: RUN_PAGE })
  const start = useStartDockerAppRun(workspaceId)
  const refresh = useRefreshDockerApp(workspaceId)
  const update = useUpdateDockerApp(workspaceId, { meta: { skipErrorToast: true } })
  const remove = useDeleteDockerApp(workspaceId)
  const [confirmMode, setConfirmMode] = useState<DockerAppRunMode | null>(null)
  const [deleting, setDeleting] = useState(false)
  const [editing, setEditing] = useState(false)
  const [compose, setCompose] = useState("")
  const [timeout, setTimeoutSeconds] = useState("")
  const [editError, setEditError] = useState<string | null>(null)
  const [groupIds, setGroupIds] = useState<string[]>([])
  const [values, setValues] = useState<TemplateValues>({})
  const [secrets, setSecrets] = useState<TemplateValues>({})
  const [problems, setProblems] = useState<Record<string, string>>({})
  const { data: templates } = useGetDockerTemplateList(workspaceId)
  const revealValue = useRevealDockerTemplateValue(workspaceId)
  const { data: allSecrets } = useGetSecretList(editing ? workspaceId : undefined)
  const { data: groups } = useGetSecretGroupList(workspaceId)
  const editor = useRef<EditorView | null>(null)
  const insert = (text: string) => {
    const view = editor.current
    if (!view) return
    view.dispatch(view.state.replaceSelection(text))
    view.focus()
  }

  if (isLoading || !workspaceId)
    return <div className="p-6 text-xs text-muted-foreground">Loading…</div>
  if (!app) {
    return (
      <div className="space-y-3 p-6">
        <p className="text-sm font-semibold">Docker app not found</p>
        {error && <p className="text-xs text-muted-foreground">{getErrorMessage(error)}</p>}
        <Button variant="outline" render={<Link to="/docker-apps" />}>
          <ArrowLeft data-icon="inline-start" />
          Back to Docker apps
        </Button>
      </div>
    )
  }

  const run = (mode: DockerAppRunMode) =>
    start.mutate(
      { appId, request: { mode, fromRunId: null } },
      {
        onSuccess: (started) => {
          setConfirmMode(null)
          void navigate({ to: "/docker-app-runs/$runId", params: { runId: started.id } })
        },
      }
    )
  const template = app.template
    ? templates?.find((t: DockerTemplate) => t.name === app.template)
    : undefined
  const openEditor = () => {
    setCompose(app.compose ?? "")
    setValues(app.inputs)
    // Inputs referencing a workspace secret show their reference (not a secret); stored values stay empty = keep.
    setSecrets(
      Object.fromEntries(
        Object.entries(app.templateSecrets).map(([input, name]) => [input, secretReference(name)])
      )
    )
    setProblems({})
    setGroupIds(app.secretGroupIds)
    setTimeoutSeconds(String(app.timeoutSeconds))
    setEditError(null)
    setEditing(true)
  }
  const save = () => {
    setEditError(null)
    setProblems({})
    update.mutate(
      {
        appId,
        // A template app is edited through its inputs; an empty secret field keeps the stored value.
        request: app.template
          ? {
              compose: null,
              timeoutSeconds: Number(timeout) || null,
              secretGroupIds: groupIds,
              inputs: values,
              secretInputs: Object.fromEntries(
                Object.entries(secrets).filter(
                  ([input, v]) => v && v !== secretReference(app.templateSecrets[input] ?? "")
                )
              ),
            }
          : { compose, timeoutSeconds: Number(timeout) || null, secretGroupIds: groupIds },
      },
      {
        onSuccess: () => setEditing(false),
        onError: (e) =>
          getErrorCode(e) === "DOCKER_APP_TEMPLATE_INPUT_INVALID"
            ? setProblems(templateProblems(getErrorDetails(e)))
            : setEditError(getErrorMessage(e)),
      }
    )
  }

  return (
    <div className="flex h-full flex-col gap-4 p-6">
      <div className="flex flex-col justify-between gap-3 border-b pb-4 sm:flex-row sm:items-center">
        <div className="space-y-1.5">
          <Link
            to="/docker-apps"
            className="flex items-center gap-1.5 text-xs text-muted-foreground hover:text-foreground"
          >
            <ArrowLeft className="size-3.5" />
            Docker apps
          </Link>
          <div className="flex flex-wrap items-center gap-2.5">
            <h1 className="text-page-title">{app.name}</h1>
            <ToneBadge tone={app.deployed ? "success" : "muted"}>
              {app.deployed ? "deployed" : "not deployed"}
            </ToneBadge>
            <ToneBadge tone="muted">rev {app.revision}</ToneBadge>
          </div>
          <p className="text-xs text-muted-foreground">
            on {app.dockerHostName ?? "a deleted host"} · project{" "}
            <span className="font-mono">{app.name}</span>
            {app.template && (
              <>
                {" "}
                · template {template?.title ?? app.template} v{app.templateVersion}
              </>
            )}{" "}
            · start timeout {app.timeoutSeconds}s ·{" "}
            {app.lastAppliedAt ? `applied ${formatAgo(app.lastAppliedAt)}` : "never applied"}
          </p>
          {app.secretRefs.length > 0 && (
            <p className="text-xs text-muted-foreground">
              Secrets: <span className="font-mono">{app.secretRefs.join(", ")}</span> from{" "}
              <span className="font-mono">
                {app.secretGroupIds
                  .map((id) => groups?.find((g) => g.id === id)?.name ?? "?")
                  .join(", ")}
              </span>
            </p>
          )}
        </div>
        <div className="flex flex-wrap gap-2">
          <Button
            variant="outline"
            disabled={app.composeUnreadable || (Boolean(app.template) && !template)}
            onClick={openEditor}
          >
            <Icon name="edit" data-icon="inline-start" />
            {app.template ? "Edit settings" : "Edit compose"}
          </Button>
          <Button
            variant="outline"
            disabled={start.isPending || app.composeUnreadable}
            onClick={() => run("plan")}
          >
            <Icon name="plan" data-icon="inline-start" />
            Plan
          </Button>
          <Button
            disabled={start.isPending || app.composeUnreadable}
            onClick={() => setConfirmMode("apply")}
          >
            <Icon name="apply" data-icon="inline-start" />
            Apply
          </Button>
          {app.deployed && (
            <Button
              variant="outline"
              disabled={start.isPending}
              onClick={() => setConfirmMode("uninstall")}
            >
              Uninstall
            </Button>
          )}
          <IconButton
            icon="delete"
            label={`Delete ${app.name}`}
            tone="danger"
            onClick={() => setDeleting(true)}
          />
        </div>
      </div>

      {app.composeUnreadable && (
        <div
          role="alert"
          className="rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
        >
          The compose file cannot be decrypted (the encryption keys of this installation changed).
          {app.template ? " Save its settings again." : " Paste it again with Edit compose."}
        </div>
      )}

      <div className="overflow-hidden rounded-xl border bg-card">
        <div className="flex h-9 items-center gap-2 border-b px-3 text-xs">
          <span className="font-semibold">Containers</span>
          <span className="font-mono text-muted-foreground">{app.containers.length}</span>
          <span className="text-muted-foreground">
            {app.containersAt ? `read ${formatAgo(app.containersAt)}` : "not read yet"}
          </span>
          <IconButton
            className="ml-auto"
            icon="refresh"
            label="Read the containers on the host now"
            loading={refresh.isPending}
            onClick={() => refresh.mutate(appId)}
          />
        </div>
        <ContainerTable
          containers={app.containers}
          empty={
            app.deployed
              ? "No containers: refresh to read them from the host."
              : "Nothing deployed."
          }
        />
      </div>

      <div className="overflow-hidden rounded-xl border bg-card">
        <div className="flex h-9 items-center gap-2 border-b px-3 text-xs">
          <span className="font-semibold">Runs</span>
          <span className="font-mono text-muted-foreground">{runs?.total ?? "…"}</span>
        </div>
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead className="px-3">Mode</TableHead>
              <TableHead className="px-3">Status</TableHead>
              <TableHead className="px-3">Revision</TableHead>
              <TableHead className="px-3">By</TableHead>
              <TableHead className="px-3">Queued</TableHead>
              <TableHead className="px-3">Duration</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {(runs?.items.length ?? 0) === 0 && (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={6} className="px-3 py-4 text-center text-muted-foreground">
                  No runs yet: plan to check the compose file on the host.
                </TableCell>
              </TableRow>
            )}
            {runs?.items.map((r) => (
              <TableRow
                key={r.id}
                className="cursor-pointer"
                onClick={() =>
                  void navigate({ to: "/docker-app-runs/$runId", params: { runId: r.id } })
                }
              >
                <TableCell className="px-3">
                  <DockerRunModeBadge mode={r.mode} />
                </TableCell>
                <TableCell className="px-3">
                  <RunStatusBadge status={r.status} />
                </TableCell>
                <TableCell className="px-3 font-mono">{r.revision ?? "—"}</TableCell>
                <TableCell className="px-3 text-subtle-foreground">{r.triggeredBy}</TableCell>
                <TableCell className="px-3 text-muted-foreground">
                  {formatAgo(r.queuedAt)}
                </TableCell>
                <TableCell className="px-3 text-muted-foreground">
                  {r.startedAt ? formatDuration(r.startedAt, r.finishedAt) : "—"}
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </div>

      <Sheet open={editing} onOpenChange={setEditing}>
        <SheetContent side="right" className="w-full gap-3 p-4 data-[side=right]:sm:max-w-3xl">
          <div>
            <SheetTitle className="text-sm">Edit {app.name}</SheetTitle>
            <SheetDescription className="text-xs">
              Saved changes take effect on the next apply.
            </SheetDescription>
          </div>
          {editError && (
            <div
              role="alert"
              className="rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
            >
              {editError}
            </div>
          )}
          <label className="flex items-center gap-2 text-xs">
            Start timeout (seconds)
            <Input
              className="w-28"
              type="number"
              value={timeout}
              onChange={(e) => setTimeoutSeconds(e.target.value)}
            />
          </label>
          {workspaceId && (
            <DockerSecretGroupField
              groups={groups ?? []}
              workspaceId={workspaceId}
              value={groupIds}
              onChange={setGroupIds}
              disabled={update.isPending}
            />
          )}
          {template ? (
            <>
              <TemplateInputsForm
                template={template}
                values={values}
                secrets={secrets}
                onValuesChange={setValues}
                onSecretsChange={setSecrets}
                problems={problems}
                editing
                disabled={update.isPending}
                workspaceSecrets={resolvedSecrets(allSecrets ?? [], groupIds)}
                storedInputs={template.inputs
                  .filter((i) => i.type === "secret" && !(i.name in app.templateSecrets))
                  .map((i) => i.name)}
                onReveal={async (input) => (await revealValue.mutateAsync({ appId, input })).value}
              />
              <p className="text-xs text-muted-foreground">
                Compose file generated from the template (read-only; saving renders it again).
              </p>
              <div className="min-h-0 flex-1 overflow-hidden rounded-lg border">
                <YamlEditor value={app.compose ?? ""} readOnly />
              </div>
            </>
          ) : (
            <>
              <div className="flex justify-end">
                <SecretPicker
                  secrets={resolvedSecrets(allSecrets ?? [], groupIds)}
                  onInsert={insert}
                  disabled={update.isPending}
                />
              </div>
              <div className="min-h-0 flex-1 overflow-hidden rounded-lg border">
                <YamlEditor
                  value={compose}
                  onChange={setCompose}
                  onCreateEditor={(view) => (editor.current = view)}
                />
              </div>
            </>
          )}
          <div className="flex justify-end gap-2">
            <Button variant="outline" onClick={() => setEditing(false)}>
              Cancel
            </Button>
            <Button disabled={update.isPending} onClick={save}>
              {update.isPending && <Spinner data-icon="inline-start" />}
              Save
            </Button>
          </div>
        </SheetContent>
      </Sheet>

      <ConfirmDialog
        open={confirmMode !== null}
        onOpenChange={(open) => !open && setConfirmMode(null)}
        destructive={confirmMode === "uninstall"}
        title={confirmMode === "uninstall" ? `Uninstall ${app.name}` : `Apply ${app.name}`}
        description={
          confirmMode === "uninstall"
            ? "Runs docker compose down on the host: the containers stop and are removed. Volumes and the project directory are kept."
            : "Writes the compose file on the host, pulls the images and starts the services (docker compose up)."
        }
        confirmLabel={confirmMode === "uninstall" ? "Uninstall" : "Apply"}
        pendingLabel="Starting…"
        isPending={start.isPending}
        onConfirm={() => confirmMode && run(confirmMode)}
      />
      <ConfirmDialog
        open={deleting}
        onOpenChange={setDeleting}
        destructive
        title={`Delete ${app.name}`}
        description={
          app.deployed
            ? "The app is deployed: this forgets it in TimeOps and leaves its containers running on the host. Uninstall it first to stop them."
            : "Removes the Docker app from TimeOps. Its run history stays."
        }
        confirmLabel={app.deployed ? "Forget" : "Delete"}
        confirmText={app.name}
        pendingLabel="Deleting…"
        isPending={remove.isPending}
        onConfirm={() =>
          remove.mutate(
            { appId, forget: app.deployed },
            { onSuccess: () => void navigate({ to: "/docker-apps" }) }
          )
        }
      />
    </div>
  )
}
