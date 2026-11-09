import type { AuthMethod } from "@/@types/models"

export const authMethodLabel: Record<AuthMethod, string> = {
  workspace_key: "TimeOps key",
  password: "Password",
  ssh_key: "SSH key",
}
