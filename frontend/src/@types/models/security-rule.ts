// Security rule types come from the Api's OpenAPI document (pnpm gen:api); these are readable aliases only.
import type { components } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type SecurityRule = Schemas["SecurityRuleResponse"]
export type SecurityRuleList = Schemas["SecurityRuleListResponse"]
export type SecurityRuleKind = Schemas["SecurityRuleKind"]
export type SecurityRuleAction = Schemas["SecurityRuleAction"]
export type SecurityRuleField = Schemas["SecurityRuleField"]
export type SecurityRuleOperator = Schemas["SecurityRuleOperator"]
export type SecurityRuleCondition = Schemas["SecurityRuleCondition"]
export type CreateSecurityRuleRequest = Schemas["CreateSecurityRuleRequest"]
export type UpdateSecurityRuleRequest = Schemas["UpdateSecurityRuleRequest"]
