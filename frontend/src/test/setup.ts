import { cleanup } from "@testing-library/react"
import { afterEach, beforeEach } from "vitest"

import { api } from "@/lib/api"

// jsdom has no scrolling; the router asks for it on navigation.
window.scrollTo = () => {}

// A test fakes the service methods it needs; a call it forgot fails here instead of reaching the network.
beforeEach(() => {
  api.defaults.adapter = () => Promise.reject(new Error("Unexpected Api call in a test."))
})

afterEach(cleanup)
