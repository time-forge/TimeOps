export const delay = (ms = 200) => new Promise<void>((resolve) => setTimeout(resolve, ms))

const minutesAgo = (minutes: number) => new Date(Date.now() - minutes * 60_000).toISOString()
export { minutesAgo }
