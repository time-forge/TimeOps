import { runs } from "@/mocks/data"
import { delay } from "@/mocks/delay"

export const mockRunService = {
  getList: async () => {
    await delay()
    return runs
  },
}
