import { useState } from "react"
import { toast } from "sonner"

import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { QueryState } from "@/components/shared/query-state"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import {
  useGetTwoFactorRequirement,
  useUpdateTwoFactorRequirement,
} from "@/hooks/api/use-two-factor-requirement"
import type { TwoFactorRequirement } from "@/services/api/two-factor-service"

const SETUP_FIRST =
  "Whoever has not set it up yet can do only that until it is done, starting now, and their open terminals close. Access tokens keep working."

const CHOICES: {
  value: TwoFactorRequirement
  label: string
  description: string
  confirm: string
  done: string
}[] = [
  {
    value: "nobody",
    label: "Nobody",
    description: "Everyone decides for their own account.",
    confirm:
      "Everyone may turn it off again for their own account. Who uses it keeps using it until then.",
    done: "Two-factor authentication is optional",
  },
  {
    value: "system_admins",
    label: "System admins",
    description: "System admins must use it; everyone else decides for themselves.",
    confirm: `System admins must use it from now on. ${SETUP_FIRST}`,
    done: "Two-factor authentication is required for system admins",
  },
  {
    value: "everyone",
    label: "Everyone",
    description: "Nobody works in TimeOps without it.",
    confirm: `Every user must use it from now on. ${SETUP_FIRST}`,
    done: "Two-factor authentication is required for everyone",
  },
]

/** Settings → Security: who must use two-factor authentication (docs/api/auth.md). System admins only. */
export function TwoFactorRequirementCard() {
  const { data, isLoading, error } = useGetTwoFactorRequirement()
  const update = useUpdateTwoFactorRequirement()
  const [choosing, setChoosing] = useState<(typeof CHOICES)[number] | null>(null)

  return (
    <Card>
      <CardHeader>
        <CardTitle>Require two-factor authentication</CardTitle>
        <CardDescription>
          Who has to type a code from an app on their phone when they sign in, after the password.
        </CardDescription>
      </CardHeader>
      <CardContent>
        <QueryState isLoading={isLoading} error={error} rows={1} />
        {data && (
          <div className="space-y-2">
            <div role="radiogroup" aria-label="Required for" className="flex flex-wrap gap-2">
              {CHOICES.map((choice) => {
                const selected = choice.value === data.requiredFor
                return (
                  <Button
                    key={choice.value}
                    role="radio"
                    aria-checked={selected}
                    variant={selected ? "default" : "outline"}
                    onClick={() => !selected && setChoosing(choice)}
                  >
                    {choice.label}
                  </Button>
                )
              })}
            </div>
            <p className="text-xs text-muted-foreground">
              {CHOICES.find((c) => c.value === data.requiredFor)?.description}
            </p>
          </div>
        )}
      </CardContent>

      {data && choosing && (
        <ConfirmDialog
          open
          onOpenChange={(next) => !next && setChoosing(null)}
          title="Require two-factor authentication"
          subtitle={`Required for: ${choosing.label}`}
          description={choosing.confirm}
          confirmLabel="Save"
          isPending={update.isPending}
          onConfirm={() =>
            update.mutate(
              { requiredFor: choosing.value, changeToken: data.changeToken },
              {
                onSuccess: () => toast.success(choosing.done),
                onSettled: () => setChoosing(null),
              }
            )
          }
        />
      )}
    </Card>
  )
}
