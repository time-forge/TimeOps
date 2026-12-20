import { render, screen } from "@testing-library/react"
import { expect, it } from "vitest"

import { UsedVariables } from "@/components/runs/used-variables"

it("shows name, group and value of each applied variable", () => {
  render(
    <UsedVariables
      variables={[
        { name: "API_URL", groupName: "production", value: "https://a" },
        { name: "LOG_LEVEL", groupName: "", value: "<b>debug</b>" },
      ]}
    />
  )

  expect(screen.getByText("API_URL (production)")).toBeTruthy()
  expect(screen.getByText("https://a")).toBeTruthy()
  expect(screen.getByText("LOG_LEVEL")).toBeTruthy()
  expect(screen.getByText("<b>debug</b>")).toBeTruthy()
})

it("renders nothing without variables", () => {
  const { container } = render(<UsedVariables variables={[]} />)

  expect(container.childElementCount).toBe(0)
})
