import { Button } from "@/components/ui/button"
import { Spinner } from "@/components/ui/spinner"
import { CREATE_ACTION_LABELS, type CreateAction } from "@/lib/create-action"

const SECONDARY: CreateAction[] = ["draft", "plan"]

/**
 * The buttons of a new application's form: Create draft · Create & plan · **Create & apply** (primary). All are plain
 * buttons; the form decides what Enter does.
 */
export function CreateActions({
  isPending,
  disabled = false,
  onAction,
}: {
  isPending: boolean
  disabled?: boolean
  onAction: (action: CreateAction) => void
}) {
  return (
    <div className="flex justify-end gap-2">
      {SECONDARY.map((action) => (
        <Button
          key={action}
          type="button"
          variant="outline"
          disabled={isPending || disabled}
          onClick={() => onAction(action)}
        >
          {CREATE_ACTION_LABELS[action]}
        </Button>
      ))}
      <Button type="button" disabled={isPending || disabled} onClick={() => onAction("apply")}>
        {isPending && <Spinner data-icon="inline-start" />}
        {CREATE_ACTION_LABELS.apply}
      </Button>
    </div>
  )
}
