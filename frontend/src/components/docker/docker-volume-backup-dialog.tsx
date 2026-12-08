import { Icon } from "@/components/shared/icons"
import { IconButton } from "@/components/shared/icon-button"
import { ToneBadge } from "@/components/shared/status"
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog"
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/components/ui/tabs"
import { useCopy } from "@/hooks/use-copy"
import {
  volumeBackupCommand,
  volumeBackupFile,
  volumeDownloadCommand,
  volumeRestoreCommand,
} from "@/lib/docker-volumes"

/** What scheduled backups will do (`docs/roadmap.md` "Docker volume backups"): shown until they exist. */
const SCHEDULED_FEATURES = [
  "A schedule per volume: hourly, daily, weekly or a cron expression, in your timezone",
  "Backups kept on the server and/or in S3 storage (ObjectStore)",
  "How many to keep: the last N, N days, or at most N GB",
  "Optionally stop the app during the backup for consistent files, then start it again",
  "Database templates backed up with their dump tool (pg_dump, mysqldump, …) without stopping",
  "An alert when no backup ran for N days",
]

const HISTORY_FEATURES = [
  "Every backup of the volume: when, size, duration, status",
  "Back up now",
  "Download a backup to your computer",
  "Restore a backup into the volume in one step",
  "Delete old backups",
]

/**
 * The backup of one volume. **Manual**: the commands to run on the server (back up, copy to your computer, restore), with
 * what each does. **Scheduled** and **History & restore** list what is coming (built later, see the roadmap).
 */
export function DockerVolumeBackupDialog({
  volume,
  hostName,
  onOpenChange,
}: {
  /** The volume shown; null = closed. */
  volume: string | null
  hostName: string | null
  onOpenChange: (open: boolean) => void
}) {
  const file = volume ? volumeBackupFile(volume) : ""
  return (
    <Dialog open={volume !== null} onOpenChange={onOpenChange}>
      <DialogContent className="gap-4 sm:max-w-2xl">
        <DialogHeader>
          <DialogTitle className="flex items-center gap-2">
            <Icon name="backup" className="size-5" />
            Back up {volume}
          </DialogTitle>
          <DialogDescription>
            A copy of every file in the volume, as a compressed archive (.tgz).
          </DialogDescription>
        </DialogHeader>

        {volume && (
          <Tabs defaultValue="manual" className="gap-4">
            <TabsList>
              <TabsTrigger value="manual">Manual</TabsTrigger>
              <TabsTrigger value="scheduled">
                Scheduled <ToneBadge tone="muted">Soon</ToneBadge>
              </TabsTrigger>
              <TabsTrigger value="history">
                History &amp; restore <ToneBadge tone="muted">Soon</ToneBadge>
              </TabsTrigger>
            </TabsList>

            <TabsContent value="manual" className="space-y-5">
              <Step
                number={1}
                title="Back up on the server"
                text={
                  <>
                    Open an SSH session to{" "}
                    <span className="font-mono text-foreground">{hostName ?? "the server"}</span>{" "}
                    and run this in a directory with enough free space. It writes{" "}
                    <span className="font-mono text-foreground">{file}</span> there, owned by your
                    login user. The app can keep running (see the note on databases below).
                  </>
                }
                command={volumeBackupCommand(volume)}
              />
              <Step
                number={2}
                title="Copy it to your computer (optional)"
                text="Run this on your computer, not on the server: replace <user>@<server> with the SSH login you used."
                command={volumeDownloadCommand(file)}
              />
              <Step
                number={3}
                title="Restore (when needed)"
                text={
                  <>
                    <strong className="text-foreground">Uninstall the app first</strong>, then run
                    this on the server where the archive is. It{" "}
                    <strong className="text-foreground">deletes everything in the volume</strong>{" "}
                    and puts back the archive&apos;s files; apply the app again afterwards.
                  </>
                }
                command={volumeRestoreCommand(volume, file)}
              />
              <ul className="list-disc space-y-1 rounded-lg border bg-muted/30 py-3 pr-4 pl-8 text-xs text-muted-foreground">
                <li>Back up every volume of the app: each command copies one volume.</li>
                <li>
                  A database volume copied while the database writes can be inconsistent: uninstall
                  the app first, or use the database&apos;s own dump tool (pg_dump, mysqldump).
                </li>
                <li>
                  The commands use the small <span className="font-mono">alpine</span> image (pulled
                  once).
                </li>
              </ul>
            </TabsContent>

            <TabsContent value="scheduled">
              <ComingSoon
                title="Scheduled backups are coming"
                text="Until then, run the manual command, e.g. from cron on the server."
                features={SCHEDULED_FEATURES}
              />
            </TabsContent>

            <TabsContent value="history">
              <ComingSoon
                title="Backup history and one-step restore are coming"
                text="Until then, restore with the manual command (Manual tab, step 3)."
                features={HISTORY_FEATURES}
              />
            </TabsContent>
          </Tabs>
        )}
      </DialogContent>
    </Dialog>
  )
}

/** A numbered step: what it does, then the command with a copy button. */
function Step({
  number,
  title,
  text,
  command,
}: {
  number: number
  title: string
  text: React.ReactNode
  command: string
}) {
  const { copied, copy } = useCopy()
  return (
    <section className="space-y-2">
      <h3 className="text-sm font-medium">
        {number}. {title}
      </h3>
      <p className="text-xs text-muted-foreground">{text}</p>
      <div className="flex items-start gap-2 rounded-lg border bg-muted/40 p-3">
        <code className="min-w-0 flex-1 font-mono text-xs break-all whitespace-pre-wrap">
          {command}
        </code>
        <IconButton
          icon={copied ? "copied" : "copy"}
          label={`Copy: ${title.toLowerCase()}`}
          size="xs"
          onClick={() => copy(command)}
        />
      </div>
    </section>
  )
}

function ComingSoon({
  title,
  text,
  features,
}: {
  title: string
  text: string
  features: string[]
}) {
  return (
    <div className="space-y-3 rounded-lg border border-dashed p-4">
      <div className="flex items-center gap-2">
        <h3 className="text-sm font-medium">{title}</h3>
        <ToneBadge tone="info">Coming soon</ToneBadge>
      </div>
      <ul className="list-disc space-y-1 pl-5 text-xs text-muted-foreground">
        {features.map((f) => (
          <li key={f}>{f}</li>
        ))}
      </ul>
      <p className="text-xs text-muted-foreground">{text}</p>
    </div>
  )
}
