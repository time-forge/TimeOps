import { describe, expect, it } from "vitest"

import { appFormDefaults, appSchema, type AppFormValues } from "@/lib/app-form"

const form = (values: Partial<AppFormValues>) =>
  appSchema.safeParse({
    ...appFormDefaults(undefined, "cluster", "workspace"),
    name: "web",
    namespace: "apps",
    repoUrl: "https://charts.example",
    version: "1.0.0",
    ...values,
  })

const fieldsWithErrors = (values: Partial<AppFormValues>) =>
  form(values).error?.issues.map((issue) => issue.path.join(".")) ?? []

describe("chart name", () => {
  it.each(["nginx", "kube-prometheus-stack", "My_chart.v2", "team/web", " nginx "])(
    "accepts %j",
    (chart) => expect(fieldsWithErrors({ chart })).toEqual([])
  )

  it.each([
    "--set-file=leak=/etc/passwd",
    "-f",
    "nginx; id",
    "$(id)",
    "`id`",
    "nginx\n--debug",
    "/etc",
    "../chart",
    "a/../../chart",
    "https://evil.example/chart.tgz",
  ])("refuses %j at the chart field", (chart) =>
    expect(fieldsWithErrors({ chart })).toEqual(["chart"])
  )
})

describe("git source", () => {
  const git = { sourceType: "git", gitRepositoryId: "repository" } as const

  it.each(["--upload-pack=/tmp/x", "main; id", "main\n--output=x", "a..b"])(
    "refuses the revision %j",
    (gitRevision) => expect(fieldsWithErrors({ ...git, gitRevision })).toEqual(["gitRevision"])
  )

  it.each(["../apps", "/etc", "--output=/tmp/x"])("refuses the path %j", (gitPath) =>
    expect(fieldsWithErrors({ ...git, gitPath })).toEqual(["gitPath"])
  )
})
