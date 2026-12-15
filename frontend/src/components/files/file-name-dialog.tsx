import { useState } from "react"

import { Button } from "@/components/ui/button"
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog"
import { Field, FieldError, FieldLabel } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Spinner } from "@/components/ui/spinner"
import { fileNameProblem } from "@/lib/server-file"

type FileNameDialogProps = {
  title: string
  description: React.ReactNode
  initialName?: string
  submitLabel: string
  isPending: boolean
  /** The Api's answer to the last try, shown under the input. */
  error: string | null
  onSubmit: (name: string) => void
  onClose: () => void
}

/** Asks for one name: a new folder, or a rename. Mount it only while open. */
export function FileNameDialog({
  title,
  description,
  initialName = "",
  submitLabel,
  isPending,
  error,
  onSubmit,
  onClose,
}: FileNameDialogProps) {
  const [name, setName] = useState(initialName)
  const [problem, setProblem] = useState<string | null>(null)
  const message = problem ?? error

  return (
    <Dialog open onOpenChange={(open) => !open && !isPending && onClose()}>
      <DialogContent className="sm:max-w-md">
        <form
          className="space-y-4"
          onSubmit={(event) => {
            event.preventDefault()
            const found = fileNameProblem(name)
            setProblem(found)
            if (!found && !isPending) onSubmit(name)
          }}
        >
          <DialogHeader>
            <DialogTitle>{title}</DialogTitle>
            <DialogDescription>{description}</DialogDescription>
          </DialogHeader>
          <Field data-invalid={Boolean(message)}>
            <FieldLabel htmlFor="file-name">Name</FieldLabel>
            <Input
              id="file-name"
              autoFocus
              autoComplete="off"
              spellCheck={false}
              className="font-mono"
              value={name}
              readOnly={isPending} // not disabled: that would drop the focus, needed again after an error
              aria-invalid={Boolean(message)}
              onChange={(event) => {
                setName(event.target.value)
                setProblem(null)
              }}
            />
            {message && <FieldError>{message}</FieldError>}
          </Field>
          <DialogFooter>
            <Button type="button" variant="outline" disabled={isPending} onClick={onClose}>
              Cancel
            </Button>
            <Button type="submit" disabled={isPending || name === initialName}>
              {isPending && <Spinner data-icon="inline-start" />}
              {submitLabel}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
