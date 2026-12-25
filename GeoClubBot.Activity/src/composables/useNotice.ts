import { readonly, ref } from 'vue';

/** How long a notice stays: long enough to read one or two short sentences. */
export const noticeDurationMs = 6000;

/** The key changes with every notice, so the same text twice in a row is announced twice. */
const notice = ref<{ key: number; message: string } | null>(null);
let timer: ReturnType<typeof setTimeout> | undefined;
let lastKey = 0;

/**
 * Tells the user that a change was made; the notice disappears by itself. Shown by the single
 * {@link SuccessNotice}, mounted once at the app root, so it survives a switch of tabs.
 */
export function showNotice(message: string): void {
  clearTimeout(timer);
  notice.value = { key: ++lastKey, message };
  timer = setTimeout(clearNotice, noticeDurationMs);
}

/** Takes the notice away early, so that it never stands beside the error of a later change. */
export function clearNotice(): void {
  clearTimeout(timer);
  notice.value = null;
}

/** Wiring for the single {@link SuccessNotice} host component. */
export function useNotice() {
  return readonly(notice);
}
