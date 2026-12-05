/** Choices of lines to read (the Api's maximum is 5000 for pods and containers). */
export const LOG_TAIL_CHOICES = [100, 500, 1000, 5000] as const
export const DEFAULT_LOG_TAIL = 500

/** Removes ANSI colour / cursor sequences from log text (shown as plain text). */
// eslint-disable-next-line no-control-regex
export const stripAnsi = (text: string) => text.replace(/\u001b\[[0-9;?]*[ -/]*[@-~]/g, "")
