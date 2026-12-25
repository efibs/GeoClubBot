/**
 * Runs the whole start-up again by reloading the page.
 *
 * A second `DiscordSDK` in the same page would not be sound: the first one's message listener can only
 * be removed with `close()`, which also tells Discord to close the activity. Reloading drops it together
 * with anything still pending from the previous try. The iframe keeps its URL, so the query parameters
 * the SDK needs (`frame_id`, `instance_id`, `platform`) are still there.
 */
export function restartDashboard(): void {
  window.location.reload();
}
