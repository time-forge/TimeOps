import { zodResolver } from "@hookform/resolvers/zod"
import { useState } from "react"
import { useForm, useWatch } from "react-hook-form"
import { z } from "zod"

import type { Cluster } from "@/@types/models"
import { Button } from "@/components/ui/button"
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog"
import {
  Field,
  FieldDescription,
  FieldError,
  FieldGroup,
  FieldLabel,
  FieldSet,
} from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Spinner } from "@/components/ui/spinner"
import { Textarea } from "@/components/ui/textarea"
import { useImportCluster, useReplaceKubeconfig } from "@/hooks/api/use-cluster"
import { applyApiErrors } from "@/lib/form-errors"
import {
  API_SERVER_MAX,
  API_SERVER_PLACEHOLDER,
  CONTEXT_MAX,
  K3S_KUBECONFIG_COMMAND,
  KUBECONFIG_MAX,
  hasLoopbackServer,
} from "@/lib/kubeconfig"

const NAME_MAX = 100

const schema = z.object({
  name: z.string().trim().max(NAME_MAX),
  kubeconfig: z.string().trim().min(1, "Paste the kubeconfig.").max(KUBECONFIG_MAX),
  apiServer: z
    .string()
    .trim()
    .max(API_SERVER_MAX)
    .refine(
      (v) => v === "" || /^https?:\/\/\S+$/i.test(v),
      "Enter an http(s) URL, e.g. https://203.0.113.10:6443."
    ),
  context: z.string().trim().max(CONTEXT_MAX),
})
type KubeconfigForm = z.infer<typeof schema>
const FIELDS = ["name", "kubeconfig", "apiServer", "context"] as const

/**
 * Import a cluster from a pasted kubeconfig (Lens-style), or replace the kubeconfig of an imported cluster
 * (`cluster` set). The kubeconfig goes to the Api once and never comes back.
 */
export function KubeconfigDialog({
  open,
  onOpenChange,
  workspaceId,
  cluster,
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  workspaceId?: string
  cluster?: Cluster
}) {
  const replacing = Boolean(cluster)
  const importCluster = useImportCluster(workspaceId, { meta: { skipErrorToast: true } })
  const replace = useReplaceKubeconfig(workspaceId, { meta: { skipErrorToast: true } })
  const pending = importCluster.isPending || replace.isPending
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm<KubeconfigForm>({
    resolver: zodResolver(schema),
    defaultValues: {
      name: "",
      kubeconfig: "",
      apiServer: cluster?.apiServer ?? "",
      context: cluster?.context ?? "",
    },
  })
  const { errors } = form.formState
  const kubeconfig = useWatch({ control: form.control, name: "kubeconfig" })
  const apiServer = useWatch({ control: form.control, name: "apiServer" })
  const needsAddress = hasLoopbackServer(kubeconfig) && !apiServer.trim()

  /** Closing resets the form, so a pasted kubeconfig never stays in memory longer than needed. */
  const setOpen = (next: boolean) => {
    if (!next) {
      form.reset()
      setApiError(null)
    }
    onOpenChange(next)
  }

  const onError = (error: unknown) =>
    setApiError(
      applyApiErrors(error, FIELDS, form.setError, {
        codeFields: {
          CLUSTER_NAME_TAKEN: "name",
          CLUSTER_KUBECONFIG_INVALID: "kubeconfig",
          CLUSTER_API_SERVER_REQUIRED: "apiServer",
        },
      })
    )

  const onSubmit = form.handleSubmit((values) => {
    setApiError(null)
    if (!replacing && !values.name) {
      form.setError("name", { type: "required", message: "Enter a name." })
      return
    }
    const body = {
      kubeconfig: values.kubeconfig,
      context: values.context || null,
      apiServer: values.apiServer || null,
    }
    if (cluster) {
      replace.mutate(
        { clusterId: cluster.id, request: body },
        { onSuccess: () => setOpen(false), onError }
      )
    } else {
      importCluster.mutate(
        { name: values.name, ...body },
        { onSuccess: () => setOpen(false), onError }
      )
    }
  })

  return (
    <Dialog open={open} onOpenChange={setOpen}>
      <DialogContent className="sm:max-w-2xl">
        <DialogHeader>
          <DialogTitle>
            {replacing
              ? `Replace kubeconfig of ${cluster?.name}`
              : "Import cluster from kubeconfig"}
          </DialogTitle>
          <DialogDescription>
            On the k3s server run <code className="font-mono">{K3S_KUBECONFIG_COMMAND}</code> and
            paste the output. TimeOps stores it encrypted and never shows it again.
          </DialogDescription>
        </DialogHeader>
        {apiError && (
          <div
            role="alert"
            className="rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
          >
            {apiError}
          </div>
        )}
        <form onSubmit={onSubmit} noValidate>
          <FieldSet disabled={pending}>
            <FieldGroup className="gap-4">
              {!replacing && (
                <Field data-invalid={Boolean(errors.name)}>
                  <FieldLabel htmlFor="import-name">Name</FieldLabel>
                  <Input
                    id="import-name"
                    maxLength={NAME_MAX}
                    aria-invalid={Boolean(errors.name)}
                    {...form.register("name")}
                  />
                  <FieldError errors={[errors.name]} />
                </Field>
              )}
              <Field data-invalid={Boolean(errors.kubeconfig)}>
                <FieldLabel htmlFor="import-kubeconfig">Kubeconfig</FieldLabel>
                <Textarea
                  id="import-kubeconfig"
                  rows={10}
                  spellCheck={false}
                  autoComplete="off"
                  placeholder={
                    "apiVersion: v1\nclusters:\n- cluster:\n    certificate-authority-data: …\n    server: https://127.0.0.1:6443"
                  }
                  className="max-h-72 font-mono text-xs"
                  aria-invalid={Boolean(errors.kubeconfig)}
                  {...form.register("kubeconfig")}
                />
                <FieldError errors={[errors.kubeconfig]} />
              </Field>
              <div className="grid gap-4 md:grid-cols-[1fr_12rem]">
                <Field data-invalid={Boolean(errors.apiServer) || needsAddress}>
                  <FieldLabel htmlFor="import-api">API address</FieldLabel>
                  <Input
                    id="import-api"
                    placeholder={API_SERVER_PLACEHOLDER}
                    aria-invalid={Boolean(errors.apiServer)}
                    {...form.register("apiServer")}
                  />
                  <FieldDescription className="text-xs">
                    {needsAddress
                      ? "This kubeconfig points at 127.0.0.1 (the k3s server itself). Enter the server's address."
                      : "Optional: replaces the kubeconfig's server."}
                  </FieldDescription>
                  <FieldError errors={[errors.apiServer]} />
                </Field>
                <Field data-invalid={Boolean(errors.context)}>
                  <FieldLabel htmlFor="import-context">Context</FieldLabel>
                  <Input
                    id="import-context"
                    placeholder="current-context"
                    aria-invalid={Boolean(errors.context)}
                    {...form.register("context")}
                  />
                  <FieldError errors={[errors.context]} />
                </Field>
              </div>
              <div className="rounded-lg border border-warning/30 bg-warning/10 p-3 text-xs text-warning">
                TimeOps connects to the API directly, so port 6443 must be reachable from TimeOps.
                Opening it to the internet exposes the cluster API (protected only by the
                certificate): allow only TimeOps' address in the firewall.
              </div>
            </FieldGroup>
          </FieldSet>
          <DialogFooter className="mt-5">
            <Button type="button" variant="outline" onClick={() => setOpen(false)}>
              Cancel
            </Button>
            <Button type="submit" disabled={pending}>
              {pending && <Spinner data-icon="inline-start" />}
              {replacing ? "Replace kubeconfig" : "Import cluster"}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
