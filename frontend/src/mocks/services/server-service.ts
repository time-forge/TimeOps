import { servers } from "@/mocks/data"
import { delay } from "@/mocks/delay"

export const mockServerService = {
  getList: async () => {
    await delay()
    return servers
  },
}
