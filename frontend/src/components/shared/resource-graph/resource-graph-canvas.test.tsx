import { fireEvent, render, screen } from "@testing-library/react"
import { beforeAll, expect, it } from "vitest"

import { ResourceGraphCanvas } from "@/components/shared/resource-graph/resource-graph-canvas"
import { ResourceNodeShell } from "@/components/shared/resource-graph/resource-node-shell"
import { mockReactFlow } from "@/test/react-flow"

beforeAll(mockReactFlow)

const SIZE = { width: 200, height: 60 }
type Item = { id: string; parentIds: string[]; name: string }
const items: Item[] = [
  { id: "root", parentIds: [], name: "shop" },
  { id: "web", parentIds: ["root"], name: "web" },
  { id: "web-1", parentIds: ["web"], name: "shop-web-1" },
  { id: "net", parentIds: ["web-1"], name: "shop_default" },
]

function Graph({ dimmed = () => false }: { dimmed?: (item: Item) => boolean }) {
  return (
    <ResourceGraphCanvas
      items={items}
      nodeSize={SIZE}
      label="Resources of shop"
      isDimmed={dimmed}
      renderCard={(item, ctx) => (
        <ResourceNodeShell size={SIZE} name={item.name} label={`node ${item.name}`} {...ctx}>
          {item.name}
        </ResourceNodeShell>
      )}
    />
  )
}

it("shows every node and the canvas tools", async () => {
  render(<Graph />)

  for (const item of items) expect(await screen.findByText(item.name)).toBeTruthy()
  for (const tool of ["Auto layout", "Zoom in", "Zoom out", "Fit to view"])
    expect(screen.getByRole("button", { name: tool })).toBeTruthy()
})

it("hides a node's descendants when it is collapsed, and shows them again", async () => {
  render(<Graph />)
  await screen.findByText("shop-web-1")

  fireEvent.click(screen.getByRole("button", { name: "Hide children of web" }))

  expect(screen.queryByText("shop-web-1")).toBeNull()
  expect(screen.queryByText("shop_default")).toBeNull()
  expect(screen.getByText("web")).toBeTruthy()

  fireEvent.click(screen.getByRole("button", { name: "Show 1 children of web" }))

  expect(await screen.findByText("shop-web-1")).toBeTruthy()
  expect(screen.getByText("shop_default")).toBeTruthy()
})

it("gives a leaf no collapse button", async () => {
  render(<Graph />)
  await screen.findByText("shop_default")

  expect(screen.queryByRole("button", { name: /children of shop_default/ })).toBeNull()
})

it("dims the nodes the filter does not match", async () => {
  render(<Graph dimmed={(item) => item.id !== "web"} />)

  const web = await screen.findByRole("group", { name: "node web" })
  const root = screen.getByRole("group", { name: "node shop" })

  expect(web.parentElement?.className).not.toContain("opacity-35")
  expect(root.parentElement?.className).toContain("opacity-35")
})
