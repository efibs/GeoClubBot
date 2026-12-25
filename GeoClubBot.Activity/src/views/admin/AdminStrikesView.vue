<script setup lang="ts">
import { ref } from 'vue';
import PanelSection from '../../components/PanelSection.vue';
import FormField from '../../components/FormField.vue';
import MemberPicker from '../../components/MemberPicker.vue';
import ActionButton from '../../components/ActionButton.vue';
import ErrorBanner from '../../components/ErrorBanner.vue';
import ListFilter from '../../components/ListFilter.vue';
import { useAdminMembers, useAdminStrikes } from '../../queries/admin';
import { formatDate, formatDateInputValue, todayAsDateInputValue } from '../../format';
import { confirm } from '../../composables/useConfirm';
import { useMemberList } from '../../composables/useMemberList';
import { showNotice } from '../../composables/useNotice';
import type { AdminStrikeDto } from '../../types';

const strikes = useAdminStrikes();

const { data: members } = useAdminMembers();

const { filter, showHidden, shown, hideableCount, describeEmpty } = useMemberList(
  () => strikes.data?.all,
  (strike) => [strike.nickname],
  (strike) => strike.revoked,
);

const newStrikeUserId = ref<string | null>(null);
const newStrikeDate = ref(todayAsDateInputValue());

async function addStrike(): Promise<void> {
  const member = members.value?.find((m) => m.userId === newStrikeUserId.value);
  if (!member || !newStrikeDate.value) {
    return;
  }
  if (!(await confirm({ message: `Add a strike to ${member.nickname}?`, danger: true }))) {
    return;
  }
  try {
    const date = newStrikeDate.value;
    await strikes.add(member.userId, date);
    newStrikeUserId.value = null;
    showNotice(`Added a strike to ${member.nickname}, dated ${formatDateInputValue(date)}.`);
  } catch {
    // Surfaced via strikes.error.
  }
}

async function revoke(strike: AdminStrikeDto): Promise<void> {
  if (await confirm({ message: `Revoke this strike of ${strike.nickname}?`, danger: true })) {
    try {
      await strikes.revoke(strike.strikeId);
      showNotice(`Revoked the strike of ${strike.nickname} from ${formatDate(strike.timestamp)}.`);
    } catch {
      // Surfaced via strikes.error.
    }
  }
}

async function unrevoke(strike: AdminStrikeDto): Promise<void> {
  if (await confirm(`Restore this strike of ${strike.nickname}?`)) {
    try {
      await strikes.unrevoke(strike.strikeId);
      showNotice(`Restored the strike of ${strike.nickname} from ${formatDate(strike.timestamp)}.`);
    } catch {
      // Surfaced via strikes.error.
    }
  }
}
</script>

<template>
  <main class="panels" data-testid="admin-strikes-view">
    <ErrorBanner v-if="strikes.error" data-testid="error-banner">{{ strikes.error }}</ErrorBanner>

    <PanelSection title="🚨 Members with active strikes" data-testid="relevant-strikes-panel">
      <ul v-if="strikes.data && strikes.data.relevant.length > 0" class="rows">
        <li v-for="entry in strikes.data.relevant" :key="entry.nickname" class="row">
          <span class="rank">⚠️</span>
          <span class="name">{{ entry.nickname }}</span>
          <span class="value">{{ entry.numActiveStrikes }}</span>
        </li>
      </ul>
      <p v-else-if="strikes.data" class="empty-state" data-testid="relevant-strikes-empty">
        Nobody has an active strike. 🎉
      </p>
      <p v-else-if="strikes.isPending" class="empty-state">Loading…</p>
    </PanelSection>

    <PanelSection title="➕ Add strike" data-testid="add-strike-panel">
      <form class="form-stack" @submit.prevent="addStrike">
        <MemberPicker
          id="strike-member"
          v-model="newStrikeUserId"
          label="Member"
          :members="members"
          required
          data-testid="add-strike-nickname"
        />
        <FormField
          id="strike-date"
          v-model="newStrikeDate"
          label="Strike date"
          type="date"
          required
          data-testid="add-strike-date"
        />
        <div class="form-actions">
          <ActionButton
            type="submit"
            :busy="strikes.addPending"
            busy-label="Adding…"
            :disabled="strikes.busy || !newStrikeUserId"
            data-testid="add-strike-submit"
          >
            Add strike
          </ActionButton>
        </div>
      </form>
    </PanelSection>

    <PanelSection title="📜 All strikes" wide data-testid="all-strikes-panel">
      <ListFilter
        v-if="strikes.data && strikes.data.all.length > 0"
        v-model="filter"
        v-model:show-hidden="showHidden"
        name="strikes"
        label="Filter strikes by member"
        placeholder="Filter by member"
        :hidden-label="`Show revoked strikes (${hideableCount})`"
      />
      <ul v-if="shown.length > 0" class="rows">
        <li
          v-for="strike in shown"
          :key="strike.strikeId"
          class="row row-with-actions"
          :class="{ revoked: strike.revoked }"
          :data-testid="`strike-${strike.strikeId}`"
        >
          <span class="rank">{{ strike.revoked ? '↩️' : '⚡' }}</span>
          <span class="name">{{ strike.nickname }}</span>
          <span class="value">{{ formatDate(strike.timestamp) }}</span>
          <span class="sub">
            {{ strike.revoked ? 'revoked' : `expires ${formatDate(strike.expiresAt)}` }}
          </span>
          <span class="row-actions">
            <ActionButton
              v-if="!strike.revoked"
              danger
              small
              :busy="strikes.pendingStrikeId === strike.strikeId"
              busy-label="Revoking…"
              :disabled="strikes.busy"
              data-testid="strike-revoke"
              @click="revoke(strike)"
            >
              Revoke
            </ActionButton>
            <ActionButton
              v-else
              small
              :busy="strikes.pendingStrikeId === strike.strikeId"
              busy-label="Restoring…"
              :disabled="strikes.busy"
              data-testid="strike-unrevoke"
              @click="unrevoke(strike)"
            >
              Restore
            </ActionButton>
          </span>
        </li>
      </ul>
      <p v-else-if="strikes.data" class="empty-state" data-testid="all-strikes-empty">
        {{ describeEmpty({ all: 'strikes', unhidden: 'active strikes', hidden: 'revoked' }) }}
      </p>
      <p v-else-if="strikes.isPending" class="empty-state">Loading…</p>
    </PanelSection>
  </main>
</template>
