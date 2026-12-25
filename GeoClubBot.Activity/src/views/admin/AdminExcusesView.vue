<script setup lang="ts">
import { ref } from 'vue';
import PanelSection from '../../components/PanelSection.vue';
import FormField from '../../components/FormField.vue';
import MemberPicker from '../../components/MemberPicker.vue';
import ActionButton from '../../components/ActionButton.vue';
import ErrorBanner from '../../components/ErrorBanner.vue';
import ListFilter from '../../components/ListFilter.vue';
import { useAdminExcuses, useAdminMembers } from '../../queries/admin';
import {
  endOfExcuseDay,
  formatDateInputValue,
  formatExcuseDay,
  toExcuseDayInputValue,
} from '../../format';
import { confirm } from '../../composables/useConfirm';
import { useMemberList } from '../../composables/useMemberList';
import { showNotice } from '../../composables/useNotice';
import type { AdminExcuseDto } from '../../types';

const excuses = useAdminExcuses();

const { filter, showHidden, shown, hideableCount, describeEmpty } = useMemberList(
  () => excuses.data,
  (excuse) => [excuse.nickname],
  (excuse) => isPast(excuse.to),
);

/** Past as the bot sees it: the end has passed. */
function isPast(to: string): boolean {
  return new Date(to).getTime() < Date.now();
}

// One form serves both adding and editing; editingId decides which.
const editingId = ref<string | null>(null);
// Adding picks a member; editing only shows whose excuse it is (the member never changes).
const { data: members } = useAdminMembers();
const memberUserId = ref<string | null>(null);
const editingNickname = ref('');
const from = ref('');
const to = ref('');

function startEdit(excuse: AdminExcuseDto): void {
  editingId.value = excuse.excuseId;
  editingNickname.value = excuse.nickname;
  // The UTC days, as in the list: read in local time, saving an unchanged form would move the excuse.
  from.value = toExcuseDayInputValue(excuse.from);
  to.value = toExcuseDayInputValue(excuse.to);
}

function resetForm(): void {
  editingId.value = null;
  memberUserId.value = null;
  editingNickname.value = '';
  from.value = '';
  to.value = '';
}

async function submit(): Promise<void> {
  if (!from.value || !to.value) {
    return;
  }
  const range = `${formatDateInputValue(from.value)} → ${formatDateInputValue(to.value)}`;
  // Without this a past excuse would seem not to have been saved: the list leaves it out.
  const hint =
    isPast(endOfExcuseDay(to.value)) && !showHidden.value
      ? ' Past excuses are hidden in the list.'
      : '';
  try {
    if (editingId.value) {
      const nickname = editingNickname.value;
      await excuses.update(editingId.value, from.value, to.value);
      resetForm();
      showNotice(`Changed the excuse of ${nickname} to ${range}.${hint}`);
    } else {
      const member = members.value?.find((m) => m.userId === memberUserId.value);
      if (!member) {
        return;
      }
      await excuses.add(member.userId, from.value, to.value);
      resetForm();
      showNotice(`Added an excuse for ${member.nickname}: ${range}.${hint}`);
    }
  } catch {
    // Surfaced via excuses.error.
  }
}

async function remove(excuse: AdminExcuseDto): Promise<void> {
  const label = `the excuse of ${excuse.nickname} (${formatExcuseDay(excuse.from)} → ${formatExcuseDay(excuse.to)})`;
  if (await confirm({ message: `Remove ${label}? This can't be undone.`, danger: true })) {
    try {
      await excuses.remove(excuse.excuseId);
      showNotice(`Removed ${label}.`);
    } catch {
      // Surfaced via excuses.error.
    }
  }
}
</script>

<template>
  <main class="panels" data-testid="admin-excuses-view">
    <ErrorBanner v-if="excuses.error" data-testid="error-banner">{{ excuses.error }}</ErrorBanner>

    <PanelSection
      :title="editingId ? '✏️ Edit excuse' : '➕ Add excuse'"
      data-testid="excuse-form-panel"
    >
      <form class="form-stack" @submit.prevent="submit">
        <FormField
          v-if="editingId"
          id="excuse-nickname"
          v-model="editingNickname"
          label="Member"
          disabled
          data-testid="excuse-nickname"
        />
        <MemberPicker
          v-else
          id="excuse-member"
          v-model="memberUserId"
          label="Member"
          :members="members"
          required
          data-testid="excuse-nickname"
        />
        <FormField
          id="excuse-from"
          v-model="from"
          label="From"
          type="date"
          required
          data-testid="excuse-from"
        />
        <FormField
          id="excuse-to"
          v-model="to"
          label="To"
          type="date"
          required
          data-testid="excuse-to"
        />
        <div class="form-actions">
          <ActionButton
            type="submit"
            :busy="excuses.submitting"
            :busy-label="editingId ? 'Saving…' : 'Adding…'"
            :disabled="excuses.busy || (!editingId && !memberUserId)"
            data-testid="excuse-submit"
          >
            {{ editingId ? 'Save changes' : 'Add excuse' }}
          </ActionButton>
          <ActionButton v-if="editingId" danger data-testid="excuse-cancel-edit" @click="resetForm">
            Cancel
          </ActionButton>
        </div>
      </form>
    </PanelSection>

    <PanelSection title="🏖️ Excuses" wide data-testid="excuses-panel">
      <ListFilter
        v-if="excuses.data && excuses.data.length > 0"
        v-model="filter"
        v-model:show-hidden="showHidden"
        name="excuses"
        label="Filter excuses by member"
        placeholder="Filter by member"
        :hidden-label="`Show past excuses (${hideableCount})`"
      />
      <ul v-if="shown.length > 0" class="rows">
        <li
          v-for="excuse in shown"
          :key="excuse.excuseId"
          class="row row-with-actions"
          :data-testid="`excuse-${excuse.excuseId}`"
        >
          <span class="rank">🏖️</span>
          <span class="name">{{ excuse.nickname }}</span>
          <span class="value"
            >{{ formatExcuseDay(excuse.from) }} → {{ formatExcuseDay(excuse.to) }}</span
          >
          <span class="row-actions">
            <ActionButton
              small
              :disabled="excuses.busy"
              data-testid="excuse-edit"
              @click="startEdit(excuse)"
            >
              Edit
            </ActionButton>
            <ActionButton
              danger
              small
              :busy="excuses.removingId === excuse.excuseId"
              busy-label="Removing…"
              :disabled="excuses.busy"
              data-testid="excuse-remove"
              @click="remove(excuse)"
            >
              Remove
            </ActionButton>
          </span>
        </li>
      </ul>
      <p v-else-if="excuses.data" class="empty-state" data-testid="excuses-empty">
        {{
          describeEmpty({ all: 'excuses', unhidden: 'current or upcoming excuses', hidden: 'past' })
        }}
      </p>
      <p v-else-if="excuses.isPending" class="empty-state">Loading…</p>
    </PanelSection>
  </main>
</template>
