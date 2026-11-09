// Mock services are a development aid only; production builds always call the Api.
export const useMocks = import.meta.env.DEV && import.meta.env.VITE_USE_MOCKS === "true"
