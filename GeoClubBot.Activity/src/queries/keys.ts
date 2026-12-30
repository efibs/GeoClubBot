import type { Ref } from 'vue';

/**
 * Central query-key factory. Keeping keys in one place keeps `useQuery` callers and the
 * `invalidateQueries` calls in mutations in sync, and documents the cache layout at a glance.
 */
export const queryKeys = {
  session: ['session'] as const,
  dashboard: (historyDepth: number) => ['dashboard', historyDepth] as const,
  missionBoard: ['mission-board'] as const,
  todaysXp: ['todays-xp'] as const,
  profile: ['profile'] as const,
  myActivity: ['my-activity'] as const,
  myCurrentActivity: ['my-current-activity'] as const,
  myStrikes: ['my-strikes'] as const,
  reminders: ['reminders'] as const,
  guide: (key: Ref<string>) => ['guide', key] as const,
  admin: {
    lastCheckTime: ['admin', 'last-check-time'] as const,
    strikes: ['admin', 'strikes'] as const,
    excuses: ['admin', 'excuses'] as const,
    linking: ['admin', 'linking'] as const,
    // Below `linking`, so completing a request or unlinking refreshes this list, too.
    linkedAccounts: ['admin', 'linking', 'linked'] as const,
    clubStats: ['admin', 'club-stats'] as const,
    members: ['admin', 'members'] as const,
    lookup: (userId: string) => ['admin', 'lookup', userId] as const,
  },
} as const;
