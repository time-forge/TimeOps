import type { components } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type ServerFileKind = Schemas["ServerFileKind"]
export type ServerFile = Schemas["ServerFileResponse"]
export type ServerDirectory = Schemas["ServerDirectoryResponse"]
export type CreateServerDirectoryRequest = Schemas["CreateServerDirectoryRequest"]
export type RenameServerFileRequest = Schemas["RenameServerFileRequest"]
export type DeleteServerFileRequest = Schemas["DeleteServerFileRequest"]
export type UploadServerFileResult = Schemas["UploadServerFileResponse"]
