import path from "node:path"
import { tanstackRouter } from "@tanstack/router-plugin/vite"
import tailwindcss from "@tailwindcss/vite"
import react from "@vitejs/plugin-react"
import { defineConfig, loadEnv } from "vite"

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, __dirname, "")
  const apiTarget = env.VITE_API_PROXY_TARGET || "http://localhost:5000"

  return {
    // The router plugin must run before the React plugin.
    plugins: [
      tanstackRouter({ target: "react", autoCodeSplitting: true }),
      react(),
      tailwindcss(),
    ],
    resolve: {
      alias: { "@": path.resolve(__dirname, "./src") },
    },
    server: {
      port: Number(env.VITE_PORT || "5173"),
      // Dev only: the Api serves both in production, so no CORS is needed.
      proxy: {
        "/api": { target: apiTarget, changeOrigin: true },
        "/hubs": { target: apiTarget, changeOrigin: true, ws: true },
      },
    },
    build: {
      // Embedded into TimeOps.Api by its build when present (TimeOps.Api.csproj; docs/releases.md).
      outDir: "dist",
    },
  }
})
