import { useState } from "react"
import { HexColorInput, HexColorPicker } from "react-colorful"

import { Icon } from "@/components/shared/icons"
import { Button } from "@/components/ui/button"
import { Popover, PopoverContent, PopoverTrigger } from "@/components/ui/popover"
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/components/ui/tabs"
import { DEFAULT_COLOR, HEX, PRESET_HEX, TONES, TONE_FILL, isTone, toneLabel } from "@/lib/color"
import { cn } from "@/lib/utils"

/** A round sample of a colour: a theme tone (class) or a #rrggbb (inline). */
export function ColorSwatch({ color, className }: { color: string; className?: string }) {
  return isTone(color) ? (
    <span className={cn("inline-block size-4 rounded-full", TONE_FILL[color], className)} />
  ) : (
    <span
      className={cn("inline-block size-4 rounded-full border", className)}
      style={{ backgroundColor: color }}
    />
  )
}

const CUSTOM_START = PRESET_HEX[0]

/**
 * Picks a label colour. **Presets**: the theme tones (they follow light and dark) and a few fixed colours. **Custom**:
 * a colour area with a hue slider and a #rrggbb field. `value` is a tone name or #rrggbb.
 */
export function ColorPicker({
  value,
  onChange,
  disabled,
  id,
}: {
  value: string
  onChange: (color: string) => void
  disabled?: boolean
  id?: string
}) {
  const [open, setOpen] = useState(false)
  const current = value || DEFAULT_COLOR
  const [tab, setTab] = useState<"presets" | "custom">(
    isTone(current) || PRESET_HEX.includes(current) ? "presets" : "custom"
  )
  const hex = HEX.test(current) ? current : CUSTOM_START

  const pick = (color: string) => {
    onChange(color.toLowerCase())
    setOpen(false)
  }

  return (
    <Popover open={open} onOpenChange={setOpen}>
      <PopoverTrigger
        render={
          <Button
            id={id}
            type="button"
            variant="outline"
            disabled={disabled}
            className="w-40 justify-start"
            aria-label="Colour"
          />
        }
      >
        <ColorSwatch color={current} />
        <span className="truncate font-mono text-xs">{toneLabel(current) ?? current}</span>
      </PopoverTrigger>
      <PopoverContent align="start" className="w-64">
        <Tabs value={tab} onValueChange={(next) => setTab(next as "presets" | "custom")}>
          <TabsList className="w-full">
            <TabsTrigger value="presets">Presets</TabsTrigger>
            <TabsTrigger value="custom">Custom</TabsTrigger>
          </TabsList>
          <TabsContent value="presets" className="space-y-3 pt-2">
            <div>
              <p className="mb-1.5 text-[11px] text-muted-foreground">
                Theme (follows light / dark)
              </p>
              <div className="flex flex-wrap gap-1.5">
                {TONES.map((tone) => (
                  <SwatchButton
                    key={tone.value}
                    color={tone.value}
                    label={tone.label}
                    selected={current === tone.value}
                    onClick={() => pick(tone.value)}
                  />
                ))}
              </div>
            </div>
            <div>
              <p className="mb-1.5 text-[11px] text-muted-foreground">Fixed</p>
              <div className="flex flex-wrap gap-1.5">
                {PRESET_HEX.map((color) => (
                  <SwatchButton
                    key={color}
                    color={color}
                    label={color}
                    selected={current === color}
                    onClick={() => pick(color)}
                  />
                ))}
              </div>
            </div>
          </TabsContent>
          <TabsContent value="custom" className="space-y-2 pt-2">
            <HexColorPicker
              color={hex}
              onChange={(next) => onChange(next.toLowerCase())}
              className="w-full! rounded-lg"
            />
            <div className="flex items-center gap-2">
              <ColorSwatch color={hex} className="size-6 shrink-0" />
              <HexColorInput
                color={hex}
                onChange={(next) => HEX.test(next) && onChange(next.toLowerCase())}
                prefixed
                aria-label="Hex colour"
                className="h-8 w-full min-w-0 rounded-md border bg-transparent px-2 font-mono text-xs uppercase outline-none focus-visible:ring-2 focus-visible:ring-ring"
              />
            </div>
          </TabsContent>
        </Tabs>
      </PopoverContent>
    </Popover>
  )
}

function SwatchButton({
  color,
  label,
  selected,
  onClick,
}: {
  color: string
  label: string
  selected: boolean
  onClick: () => void
}) {
  return (
    <Button
      type="button"
      variant="ghost"
      size="icon-sm"
      title={label}
      aria-label={label}
      aria-pressed={selected}
      onClick={onClick}
    >
      <span
        className={cn(
          "relative flex items-center justify-center rounded-full",
          selected && "ring-2 ring-ring ring-offset-1 ring-offset-background"
        )}
      >
        <ColorSwatch color={color} className="size-5" />
        {selected && <Icon name="copied" className="absolute size-3 text-background" />}
      </span>
    </Button>
  )
}
