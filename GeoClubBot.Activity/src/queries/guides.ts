import type { Ref } from 'vue';
import { useQuery } from '@tanstack/vue-query';
import { openGuide } from '../api';
import { queryKeys } from './keys';

/** The address of a guide's page. Never cached past the tab: its ticket runs out after some hours. */
export function useGuidePage(key: Ref<string>) {
  return useQuery({
    queryKey: queryKeys.guide(key),
    queryFn: () => openGuide(key.value),
    staleTime: Infinity,
    gcTime: 0,
    retry: false,
  });
}
