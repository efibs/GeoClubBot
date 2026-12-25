import { computed, ref } from 'vue';

/**
 * A list filtered by member name, which can also leave out entries that are over and done with
 * (revoked strikes, past excuses) until the user asks for them.
 */
export function useMemberList<T>(
  items: () => readonly T[] | undefined,
  namesOf: (item: T) => string[],
  isHiddenByDefault: (item: T) => boolean = () => false,
) {
  const filter = ref('');
  const showHidden = ref(false);

  const matching = computed(() => {
    const wanted = filter.value.trim().toLowerCase();
    return (items() ?? []).filter((item) =>
      namesOf(item).some((name) => name.toLowerCase().includes(wanted)),
    );
  });
  const shown = computed(() =>
    showHidden.value ? matching.value : matching.value.filter((item) => !isHiddenByDefault(item)),
  );
  /** Entries matching the name filter that are hidden unless `showHidden` is on. */
  const hideableCount = computed(() => matching.value.filter(isHiddenByDefault).length);

  /** Why the list is empty, naming what is hidden so that it is never taken for missing. */
  function describeEmpty(words: { all: string; unhidden: string; hidden: string }): string {
    const isFiltered = filter.value.trim() !== '' && (items() ?? []).length > 0;
    const suffix = isFiltered ? ' match this filter' : '';
    const count = showHidden.value ? 0 : hideableCount.value;
    return count === 0
      ? `No ${words.all}${suffix || ' recorded'}.`
      : `No ${words.unhidden}${suffix}. ${count} ${words.hidden} ${count === 1 ? 'is' : 'are'} hidden.`;
  }

  return { filter, showHidden, shown, hideableCount, describeEmpty };
}
