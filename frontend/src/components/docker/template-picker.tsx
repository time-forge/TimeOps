import { useState } from "react"
import { ChevronDownIcon } from "lucide-react"

import type { DockerTemplate } from "@/@types/models"
import { TemplateGallery } from "@/components/docker/template-gallery"
import { TemplateLogo } from "@/components/docker/template-logo"
import { Button } from "@/components/ui/button"
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog"

/**
 * The template field of the new Docker app form: a button that looks like a select (logo + title) and opens the template
 * gallery in a wide dialog (fixed height, the grid scrolls); the card's Select button picks it and closes the dialog.
 */
export function TemplatePicker({
  id,
  value,
  onChange,
  disabled,
}: {
  id?: string
  value: DockerTemplate | undefined
  onChange: (template: DockerTemplate) => void
  disabled?: boolean
}) {
  const [open, setOpen] = useState(false)
  return (
    <>
      <Button
        id={id}
        type="button"
        variant="outline"
        disabled={disabled}
        aria-haspopup="dialog"
        className="w-full justify-between gap-2 pr-2 pl-3 text-sm font-normal"
        onClick={() => setOpen(true)}
      >
        <span className="flex min-w-0 items-center gap-2">
          {value && <TemplateLogo icon={value.icon} className="size-4" />}
          <span className={value ? "truncate" : "truncate text-muted-foreground"}>
            {value?.title ?? "Choose a template"}
          </span>
        </span>
        <ChevronDownIcon className="size-4 text-muted-foreground" />
      </Button>
      <Dialog open={open} onOpenChange={setOpen}>
        <DialogContent className="flex h-[85vh] w-[calc(100vw-4rem)] max-w-7xl flex-col gap-5 p-6 sm:max-w-7xl">
          <DialogHeader className="shrink-0">
            <DialogTitle>Choose a template</DialogTitle>
            <DialogDescription>Select a card, then Select to use it in the form.</DialogDescription>
          </DialogHeader>
          <TemplateGallery
            className="flex-1"
            actionLabel="Select"
            selectedName={value?.name}
            onPick={(template) => {
              onChange(template)
              setOpen(false)
            }}
          />
        </DialogContent>
      </Dialog>
    </>
  )
}
