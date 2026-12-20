// Pipelines: aliases of the Api's OpenAPI types (pnpm gen:api).
import type { components, operations } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type Pipeline = Schemas["PipelineResponse"]
export type PipelineDetail = Schemas["PipelineDetailResponse"]
export type PipelineValidation = Schemas["PipelineValidationResponse"]
export type PipelineRun = Schemas["PipelineRunResponse"]
export type PipelineRunDetail = Schemas["PipelineRunDetailResponse"]
export type PipelineRunPage = Schemas["PagedResponseOfPipelineRunResponse"]
export type PipelineRunListQuery = NonNullable<operations["GetPipelineRuns"]["parameters"]["query"]>
export type PipelineRunStep = Schemas["PipelineRunStepResponse"]
export type PipelineStepStatus = Schemas["PipelineStepStatus"]
