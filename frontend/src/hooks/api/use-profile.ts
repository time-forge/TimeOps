import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { CreateProfileRequest } from "@/@types/models"
import type { ActionOptions } from "@/lib/action"
import { profileService } from "@/services/api/profile-service"

export const PROFILE_QUERY_KEYS = {
  UseGetTemplates: (search?: string) => ["UseGetTemplates", search ?? ""],
  UseGetTemplate: (name?: string) => ["UseGetTemplate", name],
  UseGetProfiles: (workspaceId?: string) => ["UseGetProfiles", workspaceId],
  UseGetProfileById: (workspaceId?: string, profileId?: string) => [
    "UseGetProfileById",
    workspaceId,
    profileId,
  ],
  UseValidateProfile: (workspaceId?: string, yaml?: string) => [
    "UseValidateProfile",
    workspaceId,
    yaml,
  ],
}

const TEMPLATES_STALE_MS = 5 * 60 * 1000

export const templateQuery = (name: string) => ({
  queryKey: PROFILE_QUERY_KEYS.UseGetTemplate(name),
  queryFn: () => profileService.getTemplate(name),
  staleTime: TEMPLATES_STALE_MS,
})

export const profileQuery = (workspaceId: string, profileId: string) => ({
  queryKey: PROFILE_QUERY_KEYS.UseGetProfileById(workspaceId, profileId),
  queryFn: () => profileService.getById(workspaceId, profileId),
})

export const useGetTemplates = (search?: string) =>
  useQuery({
    queryKey: PROFILE_QUERY_KEYS.UseGetTemplates(search),
    queryFn: () => profileService.getTemplates(search),
    staleTime: TEMPLATES_STALE_MS,
    placeholderData: keepPreviousData,
  })

export const useGetProfiles = (workspaceId?: string) =>
  useQuery({
    queryKey: PROFILE_QUERY_KEYS.UseGetProfiles(workspaceId),
    queryFn: () => profileService.getList(workspaceId!),
    enabled: Boolean(workspaceId),
  })

/** Parses YAML with the Api's strict parser (debounce the input before passing it). */
export const useValidateProfile = (workspaceId?: string, yaml?: string) =>
  useQuery({
    queryKey: PROFILE_QUERY_KEYS.UseValidateProfile(workspaceId, yaml),
    queryFn: () => profileService.validate(workspaceId!, yaml!),
    enabled: Boolean(workspaceId && yaml),
    placeholderData: keepPreviousData,
    staleTime: Infinity,
  })

const invalidateProfiles = (queryClient: ReturnType<typeof useQueryClient>) =>
  queryClient.invalidateQueries({ queryKey: ["UseGetProfiles"] })

export const useCreateProfile = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (request: CreateProfileRequest) => profileService.create(workspaceId!, request),
    onSuccess: () => invalidateProfiles(queryClient),
    meta: options?.meta,
  })
}

export const useUpdateProfile = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ profileId, yaml }: { profileId: string; yaml: string }) =>
      profileService.update(workspaceId!, profileId, yaml),
    onSuccess: () => {
      void invalidateProfiles(queryClient)
      void queryClient.invalidateQueries({ queryKey: ["UseGetProfileById"] })
    },
    meta: options?.meta,
  })
}

export const useDeleteProfile = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    meta: options?.meta,
    mutationFn: (profileId: string) => profileService.delete(workspaceId!, profileId),
    onSuccess: () => invalidateProfiles(queryClient),
  })
}
