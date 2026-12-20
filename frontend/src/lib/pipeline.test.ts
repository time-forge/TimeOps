import { expect, it } from "vitest"

import type { PipelineRunStep, PipelineStepStatus } from "@/@types/models"
import { followedStep } from "@/lib/pipeline"

const steps = (...statuses: PipelineStepStatus[]) =>
  statuses.map((status, i) => ({ id: String(i), status }) as PipelineRunStep)

it.each<[PipelineStepStatus[], string | undefined]>([
  [["succeeded", "running", "pending"], "1"],
  [["succeeded", "failed", "skipped"], "1"],
  [["succeeded", "succeeded"], "1"],
  [["pending", "pending"], "0"],
  [["skipped", "skipped"], "0"],
  [[], undefined],
])("follows the step that matters: %j", (statuses, id) => {
  expect(followedStep(steps(...statuses))?.id).toBe(id)
})
