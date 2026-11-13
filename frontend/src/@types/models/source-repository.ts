// Source repository types come from the Api's OpenAPI document (pnpm gen:api); these are readable aliases only.
import type { components } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type SourceRepository = Schemas["SourceRepositoryResponse"]
export type SourceAuthType = Schemas["SourceAuthType"]
export type CreateSourceRepositoryRequest = Schemas["CreateSourceRepositoryRequest"]
export type UpdateSourceRepositoryRequest = Schemas["UpdateSourceRepositoryRequest"]
export type TestSourceRepositoryRequest = Schemas["TestSourceRepositoryRequest"]
export type TestSourceConnectionRequest = Schemas["TestSourceConnectionRequest"]
export type SourceTestResult = Schemas["SourceTestResponse"]
