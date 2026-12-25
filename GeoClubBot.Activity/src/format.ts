import type { MissionCompletionDto } from './types';

/** Leaderboard depth presets. `historyDepth` is the number of un-excused weekly checks averaged. */
export interface DepthOption {
  label: string;
  /** Contains the visible label, so voice control finds the button by what it shows. */
  accessibleLabel: string;
  value: number;
}

// The labels are built from the depth sent to the server, so they cannot drift apart.
export const depthOptions: DepthOption[] = [4, 8, 14].map((value) => ({
  label: `${value} weekly checks`,
  accessibleLabel: `Average over the last ${value} weekly checks`,
  value,
}));

export const defaultHistoryDepth = depthOptions[0].value;

/** Rounds and formats an average-XP value, e.g. `1,234 XP`. */
export function formatXp(value: number): string {
  return `${Math.round(value).toLocaleString('en-US')} XP`;
}

/** A medal for the top three ranks, otherwise `#N`. */
export function rankBadge(rank: number): string {
  switch (rank) {
    case 1:
      return '🥇';
    case 2:
      return '🥈';
    case 3:
      return '🥉';
    default:
      return `#${rank}`;
  }
}

/** A flame run scaled (loosely) to the streak length, for a bit of celebratory flair. */
export function streakFlames(currentStreak: number): string {
  if (currentStreak <= 0) {
    return '';
  }
  const count = Math.min(3, Math.ceil(currentStreak / 7));
  return '🔥'.repeat(count);
}

export function formatStreak(days: number): string {
  return `${days} ${days === 1 ? 'day' : 'days'}`;
}

/** Turns an ISO country code into its flag emoji; falls back to a globe for odd values. */
export function countryFlag(countryCode: string): string {
  const code = countryCode.trim().toUpperCase();
  if (!/^[A-Z]{2}$/.test(code)) {
    return '🌍';
  }
  return String.fromCodePoint(...[...code].map((char) => 0x1f1e6 + char.charCodeAt(0) - 65));
}

/** Formats a 0..1 rate as a whole percent, with an em dash for missing values. */
export function formatPercent(rate: number | null | undefined): string {
  return rate == null ? '—' : `${Math.round(rate * 100)}%`;
}

/** The narrow weekday label ("M", "T", …) of an ISO date, computed in UTC like the backend. */
export function weekdayInitial(isoDate: string): string {
  return new Date(`${isoDate}T00:00:00Z`).toLocaleDateString('en-US', {
    weekday: 'narrow',
    timeZone: 'UTC',
  });
}

/**
 * A short relative time like "in 3h", "5m ago" or "in 2d" from an ISO timestamp. `now` is injectable
 * so tests stay deterministic.
 */
export function formatRelative(iso: string, now: Date = new Date()): string {
  const diffMs = new Date(iso).getTime() - now.getTime();
  const minutes = Math.round(Math.abs(diffMs) / 60_000);
  const text =
    minutes < 60
      ? `${minutes}m`
      : minutes < 48 * 60
        ? `${Math.round(minutes / 60)}h`
        : `${Math.round(minutes / (24 * 60))}d`;
  return diffMs >= 0 ? `in ${text}` : `${text} ago`;
}

/** The two largest units of a duration in hours, e.g. `2d 3h`, `4h 12m`, `35m` or `<1m`. */
export function formatHours(hours: number): string {
  const totalMinutes = Math.floor(hours * 60);
  if (totalMinutes < 1) {
    return '<1m';
  }
  const days = Math.floor(totalMinutes / (24 * 60));
  const remainingHours = Math.floor((totalMinutes % (24 * 60)) / 60);
  const minutes = totalMinutes % 60;
  if (days > 0) {
    return remainingHours > 0 ? `${days}d ${remainingHours}h` : `${days}d`;
  }
  if (remainingHours > 0) {
    return minutes > 0 ? `${remainingHours}h ${minutes}m` : `${remainingHours}h`;
  }
  return `${minutes}m`;
}

/** E.g. `avg 1d 4h over 5 missions · 1 never finished · open claim held 2d 3h`. */
export function formatMissionCompletion(completion: MissionCompletionDto): string {
  const parts: string[] = [];
  if (completion.averageCompletionHours != null) {
    const missions = completion.completedCount === 1 ? 'mission' : 'missions';
    parts.push(
      `avg ${formatHours(completion.averageCompletionHours)} over ${completion.completedCount} ${missions}`,
    );
  } else {
    parts.push('no claimed mission finished');
  }
  if (completion.abandonedCount > 0) {
    parts.push(`${completion.abandonedCount} never finished`);
  }
  if (completion.openClaimHours != null) {
    parts.push(`open claim held ${formatHours(completion.openClaimHours)}`);
  }
  return parts.join(' · ');
}

/** A compact date like "Jul 4, 2026" from an ISO timestamp. */
export function formatDate(iso: string): string {
  return new Date(iso).toLocaleDateString('en-US', {
    year: 'numeric',
    month: 'short',
    day: 'numeric',
  });
}

/**
 * The calendar day an excuse starts or ends on. Admins enter those as UTC days, so in local time the
 * end of the last day would read as the day after.
 */
export function formatExcuseDay(iso: string): string {
  return new Date(iso).toLocaleDateString('en-US', {
    year: 'numeric',
    month: 'short',
    day: 'numeric',
    timeZone: 'UTC',
  });
}

/** The day {@link formatExcuseDay} shows, as "yyyy-MM-dd" for an `<input type="date">`. */
export function toExcuseDayInputValue(iso: string): string {
  return new Date(iso).toISOString().slice(0, 10);
}

/** The last moment of an excuse whose last day was picked as "yyyy-MM-dd": that whole UTC day counts. */
export function endOfExcuseDay(value: string): string {
  return `${value}T23:59:59.999Z`;
}

/** E.g. `1 of 2 strikes`, or `3 strikes, only 2 allowed` once over the limit (as the bot says it). */
export function formatStrikeCount(count: number, max: number): string {
  const strikes = (n: number) => `${n} ${n === 1 ? 'strike' : 'strikes'}`;
  return count > max ? `${strikes(count)}, only ${max} allowed` : `${count} of ${strikes(max)}`;
}

/**
 * The local calendar date ("yyyy-MM-dd") of an ISO timestamp, for `<input type="date">`. Uses the
 * same local time zone as {@link formatDate}. The days of an excuse are UTC days instead:
 * {@link toExcuseDayInputValue}.
 */
export function toDateInputValue(iso: string): string {
  const date = new Date(iso);
  const year = date.getFullYear();
  const month = String(date.getMonth() + 1).padStart(2, '0');
  const day = String(date.getDate()).padStart(2, '0');
  return `${year}-${month}-${day}`;
}

/** {@link formatDate} for a date input's value ("yyyy-MM-dd"), which names a day, not an instant. */
export function formatDateInputValue(value: string): string {
  return formatDate(`${value}T00:00:00`);
}

/** Today's local calendar date ("yyyy-MM-dd"), for seeding an `<input type="date">`. */
export function todayAsDateInputValue(): string {
  return toDateInputValue(new Date().toISOString());
}
