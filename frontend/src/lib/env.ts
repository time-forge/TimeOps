// Mock services are a development aid for resources the Api does not serve yet; production builds always call the Api.
// Auth and workspaces are always real. Remove a resource from the list (and its mock) when its endpoint ships.
export const useMocks = import.meta.env.DEV && import.meta.env.VITE_USE_MOCKS === "true"

export const MOCKED_RESOURCES = ["servers", "clusters", "runs", "kube"] as const
