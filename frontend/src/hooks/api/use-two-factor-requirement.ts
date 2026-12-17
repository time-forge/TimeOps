import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { ActionOptions } from "@/lib/action"
import { twoFactorService } from "@/services/api/two-factor-service"

export const TWO_FACTOR_REQUIREMENT_QUERY_KEYS = {
  UseGetTwoFactorRequirement: () => ["UseGetTwoFactorRequirement"],
}

export const useGetTwoFactorRequirement = () =>
  useQuery({
    queryKey: TWO_FACTOR_REQUIREMENT_QUERY_KEYS.UseGetTwoFactorRequirement(),
    queryFn: twoFactorService.getRequirement,
  })

/** A save based on an older read answers 409 CONCURRENCY_CONFLICT: the setting is reloaded then. */
export const useUpdateTwoFactorRequirement = (options?: ActionOptions) => {
  const queryClient = useQueryClient()
  const queryKey = TWO_FACTOR_REQUIREMENT_QUERY_KEYS.UseGetTwoFactorRequirement()
  return useMutation({
    mutationFn: twoFactorService.updateRequirement,
    onSuccess: (saved) => {
      queryClient.setQueryData(queryKey, saved)
      // The account page says whether it is required for this user.
      void queryClient.invalidateQueries({ queryKey: ["UseGetTwoFactor"] })
    },
    onError: () => queryClient.invalidateQueries({ queryKey }),
    meta: options?.meta,
  })
}
