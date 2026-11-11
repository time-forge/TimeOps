import { Check, Monitor, Moon, Sun } from "lucide-react"

import { Icon } from "@/components/shared/icons"

import { Button } from "@/components/ui/button"
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"
import type { ThemeChoice } from "@/lib/theme"
import { useThemeStore } from "@/store/theme"

const CHOICES: { value: ThemeChoice; label: string; icon: typeof Sun }[] = [
  { value: "light", label: "Light", icon: Sun },
  { value: "dark", label: "Dark", icon: Moon },
  { value: "system", label: "System", icon: Monitor },
]

/** Header: Sun / Moon (reference) opening Light · Dark · System. */
export function ThemeToggle() {
  const { choice, theme, setChoice } = useThemeStore()

  return (
    <DropdownMenu>
      <DropdownMenuTrigger
        render={<Button variant="outline" size="icon-sm" aria-label="Change theme" />}
      >
        <Icon
          name={theme === "dark" ? "themeDark" : "themeLight"}
          className={theme === "dark" ? "text-info" : "text-warning"}
        />
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end" className="w-36">
        {CHOICES.map(({ value, label, icon: Icon }) => (
          <DropdownMenuItem key={value} onClick={() => setChoice(value)}>
            <Icon />
            {label}
            {choice === value && <Check className="ml-auto" />}
          </DropdownMenuItem>
        ))}
      </DropdownMenuContent>
    </DropdownMenu>
  )
}
