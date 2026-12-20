import { Link } from "@tanstack/react-router"
import { CheckCircle2, CircleDashed, Info, Loader2, RotateCw, XCircle } from "lucide-react"

import type { App, AppHealth, AppRun } from "@/@types/models"
import { HealthText } from "@/components/apps/detail/health-icon"
import { Icon } from "@/components/shared/icons"
import { Button } from "@/components/ui/button"
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip"
import { sourceLabel } from "@/lib/app-tree"
import { formatAgo } from "@/lib/format"

/**
 * The three columns under the toolbar (reference: App Health / Sync Status / Last Sync). TimeOps has no Git commit:
 * "synced to" is the applied revision and chart version; sync is manual (Plan, then Apply).
 */
export function AppStatusBanner({
  app,
  health,
  healthNote,
  lastApply,
  onPlan,
}: {
  app: App
  health: AppHealth
  healthNote: string | null
  lastApply: AppRun | null
  onPlan: () => void
}) {
  const deployed = app.inventoryCount > 0
  const pending = deployed && (app.sourceChanged || app.secretsChanged || app.variablesChanged)
  const reasons = [
    app.sourceChanged && "the source changed (version, values or groups)",
    app.secretsChanged && `secrets changed (${app.secretRefs.join(", ")})`,
    app.variablesChanged && `variables changed (${app.variableRefs.join(", ")})`,
  ].filter(Boolean)

  return (
    <div className="grid grid-cols-1 gap-6 border-b bg-card/60 px-6 py-4 md:grid-cols-3">
      <Column
        title="App health"
        hint="The worst health of the application's own objects, read live from the cluster."
      >
        <div className="mt-2">
          <HealthText health={health} className="text-lg" />
          {healthNote && <p className="mt-1 text-xs text-muted-foreground">{healthNote}</p>}
        </div>
      </Column>

      <Column
        title="Sync status"
        hint="Whether the cluster runs the application's current source. Changes made in the cluster are found by Plan."
        className="md:border-x md:px-4"
        menu={
          <DropdownMenuItem onClick={onPlan}>
            <Icon name="show" />
            Plan (compare with the cluster)
          </DropdownMenuItem>
        }
      >
        <div className="mt-1 flex flex-wrap items-center gap-1.5 text-sm font-bold">
          {!deployed ? (
            <>
              <CircleDashed className="size-4 shrink-0 text-muted-foreground" />
              <span className="text-muted-foreground">Not deployed</span>
            </>
          ) : pending ? (
            <>
              <RotateCw className="size-4 shrink-0 animate-pulse text-warning" />
              <span className="text-warning">OutOfSync</span>
              <span className="text-xs font-normal text-muted-foreground">changes not applied</span>
            </>
          ) : (
            <>
              <CheckCircle2 className="size-4 shrink-0 text-success" />
              <span className="text-success">Synced</span>
              <span className="text-xs font-normal text-muted-foreground">to revision</span>
              <span className="font-mono text-xs text-primary">({app.revision})</span>
            </>
          )}
        </div>
        <div className="mt-1 space-y-0.5 text-xs leading-snug text-muted-foreground">
          <div>Auto sync is disabled: Plan, then Apply.</div>
          <div className="truncate">
            Source: <span className="font-medium text-foreground">{sourceLabel(app)}</span>
          </div>
          {pending && <div className="truncate text-foreground">Pending: {reasons.join("; ")}</div>}
        </div>
      </Column>

      <Column
        title="Last sync"
        hint="The application's last apply run."
        menu={
          lastApply && (
            <DropdownMenuItem
              render={<Link to="/application-runs/$runId" params={{ runId: lastApply.id }} />}
            >
              <Icon name="logs" />
              Open the run
            </DropdownMenuItem>
          )
        }
      >
        {lastApply ? (
          <LastApply run={lastApply} />
        ) : app.lastAppliedAt ? (
          // The apply is older than the runs read for the page: what the application itself recorded.
          <div className="mt-1 space-y-0.5">
            <div className="flex items-center gap-1.5 text-sm font-bold">
              <CheckCircle2 className="size-4 shrink-0 text-success" />
              <span className="text-success">Sync OK</span>
              <span className="text-xs font-normal text-muted-foreground">to</span>
              <span className="font-mono text-xs text-primary">revision {app.revision}</span>
            </div>
            <div className="text-xs text-muted-foreground">
              Succeeded {formatAgo(app.lastAppliedAt)} (
              {new Date(app.lastAppliedAt).toLocaleString()})
            </div>
          </div>
        ) : (
          <p className="mt-1 text-sm text-muted-foreground">Never applied</p>
        )}
      </Column>
    </div>
  )
}

function LastApply({ run }: { run: AppRun }) {
  const when = run.finishedAt ?? run.startedAt ?? run.queuedAt
  const active = run.status === "queued" || run.status === "running"
  const ok = run.status === "succeeded"
  return (
    <>
      <div className="mt-1 flex flex-wrap items-center gap-1.5 text-sm font-bold">
        {active ? (
          <Loader2 className="size-4 shrink-0 animate-spin text-info" />
        ) : ok ? (
          <CheckCircle2 className="size-4 shrink-0 text-success" />
        ) : (
          <XCircle className="size-4 shrink-0 text-destructive" />
        )}
        <span className={active ? "text-info" : ok ? "text-success" : "text-destructive"}>
          {active ? "Syncing" : ok ? "Sync OK" : `Sync ${run.status}`}
        </span>
        {run.revision !== null && (
          <>
            <span className="text-xs font-normal text-muted-foreground">to</span>
            <span className="font-mono text-xs text-primary">revision {run.revision}</span>
          </>
        )}
      </div>
      <div className="mt-1 space-y-0.5 text-xs leading-snug text-muted-foreground">
        <div>
          {active ? "Started" : ok ? "Succeeded" : "Finished"} {formatAgo(when)} (
          {new Date(when).toLocaleString()})
        </div>
        <div className="truncate">
          By: <span className="font-medium text-foreground">{run.triggeredBy}</span>
        </div>
        {run.errorMessage && <div className="truncate text-destructive">{run.errorMessage}</div>}
      </div>
    </>
  )
}

function Column({
  title,
  hint,
  menu,
  className,
  children,
}: {
  title: string
  hint: string
  menu?: React.ReactNode
  className?: string
  children: React.ReactNode
}) {
  return (
    <div className={`flex min-w-0 flex-col justify-between ${className ?? ""}`}>
      <div className="flex items-center justify-between">
        <div className="flex items-center gap-1 text-xs font-bold tracking-wider text-muted-foreground uppercase">
          {title}
          <Tooltip>
            <TooltipTrigger
              render={
                <button
                  type="button"
                  aria-label={hint}
                  className="inline-flex rounded-full focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none"
                />
              }
            >
              <Info className="size-3" aria-hidden />
            </TooltipTrigger>
            <TooltipContent className="max-w-64">{hint}</TooltipContent>
          </Tooltip>
        </div>
        {menu && (
          <DropdownMenu>
            <DropdownMenuTrigger
              render={
                <Button
                  variant="ghost"
                  size="icon-xs"
                  className="text-muted-foreground"
                  aria-label={`${title} actions`}
                />
              }
            >
              <Icon name="more" />
            </DropdownMenuTrigger>
            <DropdownMenuContent align="end" className="w-56">
              {menu}
            </DropdownMenuContent>
          </DropdownMenu>
        )}
      </div>
      {children}
    </div>
  )
}
