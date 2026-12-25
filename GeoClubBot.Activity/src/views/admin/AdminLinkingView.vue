<script setup lang="ts">
import { ref } from 'vue';
import PanelSection from '../../components/PanelSection.vue';
import ActionButton from '../../components/ActionButton.vue';
import ErrorBanner from '../../components/ErrorBanner.vue';
import ListFilter from '../../components/ListFilter.vue';
import { useAdminLinking } from '../../queries/admin';
import { confirm } from '../../composables/useConfirm';
import { useMemberList } from '../../composables/useMemberList';
import { showNotice } from '../../composables/useNotice';
import { openExternalLink } from '../../discord';
import type { AdminLinkedAccountsDto, AdminLinkRequestDto } from '../../types';

const linking = useAdminLinking();

// The request whose "Complete" form is open, plus the OTP the member sent via GeoGuessr DM.
const completingKey = ref<string | null>(null);
const otp = ref('');

const { filter: linkedFilter, shown: shownLinked } = useMemberList(
  () => linking.linked,
  (account) => [discordLabel(account), account.geoGuessrNickname],
);

function keyOf(accounts: AdminLinkRequestDto | AdminLinkedAccountsDto): string {
  return `${accounts.discordUserId}:${accounts.geoGuessrUserId}`;
}

/** The Discord name; the id only for someone who is not on the server. */
function discordLabel(accounts: AdminLinkRequestDto | AdminLinkedAccountsDto): string {
  return accounts.discordName ?? `Discord user ${accounts.discordUserId}`;
}

function openComplete(request: AdminLinkRequestDto): void {
  completingKey.value = keyOf(request);
  otp.value = '';
}

function closeComplete(): void {
  completingKey.value = null;
  otp.value = '';
}

async function complete(request: AdminLinkRequestDto): Promise<void> {
  if (!otp.value.trim()) {
    return;
  }
  try {
    const { nickname } = await linking.complete(
      request.discordUserId,
      request.geoGuessrUserId,
      otp.value.trim(),
    );
    closeComplete();
    showNotice(`Linked ${discordLabel(request)} to the GeoGuessr account ${nickname}.`);
  } catch {
    // Surfaced via linking.error.
  }
}

async function cancel(request: AdminLinkRequestDto): Promise<void> {
  if (
    await confirm({
      // "End", because the dialog's other button is called Cancel.
      message:
        `End the request of ${discordLabel(request)} to link the GeoGuessr account ` +
        `${request.geoGuessrNickname ?? request.geoGuessrUserId}? This can't be undone: their password ` +
        'stops working, and they would have to start again.',
      danger: true,
    })
  ) {
    try {
      await linking.cancel(request.discordUserId, request.geoGuessrUserId);
      showNotice(`Cancelled the linking request of ${discordLabel(request)}.`);
    } catch {
      // Surfaced via linking.error.
    }
  }
}

async function unlink(account: AdminLinkedAccountsDto): Promise<void> {
  if (
    await confirm({
      message:
        `Unlink ${discordLabel(account)} from the GeoGuessr account ${account.geoGuessrNickname}? ` +
        "They lose the roles that come with the link. This can't be undone: to be linked again, " +
        'they would have to start again.',
      danger: true,
    })
  ) {
    try {
      await linking.unlink(account.discordUserId, account.geoGuessrUserId);
      showNotice(
        `Unlinked ${discordLabel(account)} from the GeoGuessr account ${account.geoGuessrNickname}.`,
      );
    } catch {
      // Surfaced via linking.error.
    }
  }
}

function openProfile(url: string): void {
  // Nothing to tell when it fails: Discord's client asks the admin itself whether to open the page.
  openExternalLink(url).catch(() => {});
}
</script>

<template>
  <main class="panels" data-testid="admin-linking-view">
    <ErrorBanner v-if="linking.error" data-testid="error-banner">{{ linking.error }}</ErrorBanner>

    <PanelSection title="🔗 Open linking requests" wide data-testid="link-requests-panel">
      <p class="stat-caption">
        Complete a request only after the member sent you their one-time password as a direct
        message <strong>inside GeoGuessr</strong> — that's what proves they own the account.
      </p>
      <ul v-if="linking.data && linking.data.length > 0" class="rows">
        <li
          v-for="request in linking.data"
          :key="keyOf(request)"
          class="row row-with-actions"
          :data-testid="`link-request-${request.discordUserId}`"
        >
          <span class="rank">🔗</span>
          <span class="name">{{ discordLabel(request) }}</span>
          <span class="value">
            <a
              :href="request.profileUrl"
              target="_blank"
              rel="noopener"
              class="profile-link"
              @click.prevent="openProfile(request.profileUrl)"
              >{{ request.geoGuessrNickname ?? request.geoGuessrUserId }}</a
            >
          </span>
          <span class="row-actions" :class="{ 'complete-form': completingKey === keyOf(request) }">
            <template v-if="completingKey === keyOf(request)">
              <input
                v-model="otp"
                type="text"
                placeholder="One-time password"
                class="field-input small"
                data-testid="complete-otp-input"
                @keyup.enter="complete(request)"
              />
              <ActionButton
                small
                :busy="linking.pendingKey === keyOf(request)"
                busy-label="Linking…"
                :disabled="linking.busy"
                data-testid="complete-confirm"
                @click="complete(request)"
              >
                Confirm
              </ActionButton>
              <ActionButton
                variant="ghost"
                small
                :disabled="linking.busy"
                data-testid="complete-back"
                @click="closeComplete"
              >
                Back
              </ActionButton>
            </template>
            <template v-else>
              <ActionButton
                small
                :disabled="linking.busy"
                data-testid="link-complete"
                @click="openComplete(request)"
              >
                Complete
              </ActionButton>
              <ActionButton
                danger
                small
                :busy="linking.pendingKey === keyOf(request)"
                busy-label="Cancelling…"
                :disabled="linking.busy"
                data-testid="link-request-cancel"
                @click="cancel(request)"
              >
                Cancel
              </ActionButton>
            </template>
          </span>
        </li>
      </ul>
      <p v-else-if="linking.data" class="empty-state" data-testid="link-requests-empty">
        No open linking requests.
      </p>
      <p v-else-if="linking.isPending" class="empty-state">Loading…</p>
    </PanelSection>

    <PanelSection title="✂️ Linked members" wide data-testid="linked-panel">
      <template v-if="linking.linked && linking.linked.length > 0">
        <ListFilter
          v-model="linkedFilter"
          name="linked"
          label="Filter linked members"
          placeholder="Filter by Discord name or GeoGuessr nickname"
        />
        <ul v-if="shownLinked.length > 0" class="rows linked-rows">
          <li
            v-for="account in shownLinked"
            :key="keyOf(account)"
            class="row row-with-actions"
            :data-testid="`linked-${account.discordUserId}`"
          >
            <span class="rank">🔗</span>
            <span class="name">{{ discordLabel(account) }}</span>
            <span class="value">
              <a
                :href="account.profileUrl"
                target="_blank"
                rel="noopener"
                class="profile-link"
                @click.prevent="openProfile(account.profileUrl)"
                >{{ account.geoGuessrNickname }}</a
              >
            </span>
            <span class="row-actions">
              <ActionButton
                danger
                small
                :busy="linking.pendingKey === keyOf(account)"
                busy-label="Unlinking…"
                :disabled="linking.busy"
                data-testid="unlink"
                @click="unlink(account)"
              >
                Unlink
              </ActionButton>
            </span>
          </li>
        </ul>
        <p v-else class="empty-state" data-testid="linked-no-match">
          No linked member matches this filter.
        </p>
      </template>
      <p v-else-if="linking.linked" class="empty-state" data-testid="linked-empty">
        Nobody has linked their account yet.
      </p>
      <p v-else-if="linking.linkedPending" class="empty-state">Loading…</p>
    </PanelSection>
  </main>
</template>

<style scoped>
.profile-link {
  color: var(--accent);
}

.linked-rows {
  max-height: 420px;
  overflow-y: auto;
}

/* Beside the names there is no room on a phone: Back would be cut off. */
@media (max-width: 600px) {
  .complete-form {
    grid-column: 1 / -1;
    flex-wrap: wrap;
  }
}
</style>
