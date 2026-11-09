import axios from "axios"

import { useSessionStore } from "@/store/session"

// Relative base URL only: the same build runs behind the Vite proxy, the Api, and the desktop shell.
export const api = axios.create({
  baseURL: "/api",
  withCredentials: true,
})

api.interceptors.request.use((config) => {
  const token = useSessionStore.getState().apiToken
  if (token) config.headers.Authorization = `Bearer ${token}`
  return config
})
