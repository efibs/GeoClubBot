<script setup lang="ts">
import { computed, ref } from 'vue';
import PanelSection from './PanelSection.vue';
import FormField from './FormField.vue';
import ActionButton from './ActionButton.vue';
import ErrorBanner from './ErrorBanner.vue';
import { useSession } from '../queries/session';
import { useCancelLinkMutation, useStartLinkMutation } from '../queries/linking';
import { confirm } from '../composables/useConfirm';
import { copyText } from '../clipboard';
import { openExternalLink } from '../discord';
import { toErrorMessage } from '../api';

const { openLinkRequest, linkingAdmins } = useSession();
const start = useStartLinkMutation();
const cancel = useCancelLinkMutation();
const starting = start.isPending;
const cancelling = cancel.isPending;

const profileLink = ref('');
const copied = ref(false);
const copyFailed = ref(false);

const errorMessage = computed(() => {
  const err = start.error.value ?? cancel.error.value;
  return err ? toErrorMessage(err, 'Something went wrong. Try again.') : null;
});

async function onStart(): Promise<void> {
  cancel.reset();
  try {
    await start.mutateAsync(profileLink.value.trim());
    profileLink.value = '';
  } catch {
    // Surfaced via errorMessage.
  }
}

async function onCancel(): Promise<void> {
  if (
    !(await confirm({
      // "End", because the dialog's other button is called Cancel.
      message:
        `End your request to link the GeoGuessr account ${openLinkRequest.value?.geoGuessrUserId}? ` +
        "This can't be undone: its password stops working, and you would have to start again.",
      danger: true,
    }))
  ) {
    return;
  }
  start.reset();
  try {
    await cancel.mutateAsync();
  } catch {
    // Surfaced via errorMessage.
  }
}

function openAdminProfile(url: string): void {
  // Nothing to tell when it fails: Discord's client asks the member itself whether to open the page.
  openExternalLink(url).catch(() => {});
}

async function copyOtp(): Promise<void> {
  if (!openLinkRequest.value) {
    return;
  }
  copyFailed.value = false;
  if (await copyText(openLinkRequest.value.oneTimePassword)) {
    copied.value = true;
    setTimeout(() => {
      copied.value = false;
    }, 2000);
  } else {
    // Clipboard blocked even via the fallback — prompt the user to copy it by hand.
    copyFailed.value = true;
  }
}
</script>

<template>
  <PanelSection title="🔗 Link your GeoGuessr account" data-testid="link-account-panel">
    <template v-if="openLinkRequest">
      <p data-testid="link-otp-intro">
        Almost done! Two steps are left to link the GeoGuessr account
        <strong>{{ openLinkRequest.geoGuessrUserId }}</strong
        >:
      </p>
      <ol class="link-steps">
        <li>Copy your one-time password below.</li>
        <li data-testid="link-whom">
          <strong>In GeoGuessr</strong>, send it as a direct message to
          <template v-if="linkingAdmins.length > 0">
            <template v-for="(admin, index) in linkingAdmins" :key="admin.profileUrl">
              <template v-if="index > 0">{{
                index === linkingAdmins.length - 1 ? ' or ' : ', '
              }}</template>
              <a
                :href="admin.profileUrl"
                target="_blank"
                rel="noopener"
                data-testid="link-admin"
                @click.prevent="openAdminProfile(admin.profileUrl)"
                >{{ admin.name }}</a
              > </template
            >.
          </template>
          <template v-else>a club admin.</template>
        </li>
      </ol>
      <p class="stat-caption">
        An admin then completes the link. Never post the password on Discord.
      </p>
      <p class="otp-display" data-testid="link-otp">
        <code>{{ openLinkRequest.oneTimePassword }}</code>
        <ActionButton data-testid="link-otp-copy" @click="copyOtp">
          {{ copied ? 'Copied!' : 'Copy' }}
        </ActionButton>
      </p>
      <p v-if="copyFailed" class="stat-caption" data-testid="link-otp-copy-failed">
        Couldn't copy automatically — select the code above and copy it manually.
      </p>
      <div class="form-actions">
        <ActionButton
          danger
          :busy="cancelling"
          busy-label="Cancelling…"
          data-testid="link-cancel"
          @click="onCancel"
        >
          Cancel request
        </ActionButton>
      </div>
    </template>

    <template v-else>
      <p class="stat-caption">
        Open your GeoGuessr profile, hit the share button and paste the link here (it looks like
        https://www.geoguessr.com/user/62c353a29d0d57e7b9a3383f). Your user id alone works, too.
      </p>
      <form class="form-stack" @submit.prevent="onStart">
        <FormField
          id="profile-link"
          v-model="profileLink"
          label="Profile link"
          placeholder="https://www.geoguessr.com/user/…"
          required
          data-testid="link-profile-input"
        />
        <div class="form-actions">
          <ActionButton
            type="submit"
            :busy="starting"
            busy-label="Starting…"
            :disabled="!profileLink"
            data-testid="link-start"
          >
            Start linking
          </ActionButton>
        </div>
      </form>
    </template>

    <ErrorBanner v-if="errorMessage" data-testid="link-error">{{ errorMessage }}</ErrorBanner>
  </PanelSection>
</template>

<style scoped>
.link-steps {
  margin: 0;
  padding-left: 1.4em;
}

.link-steps a {
  color: var(--accent);
}

.otp-display {
  display: flex;
  align-items: center;
  gap: 10px;
  background: var(--bg-row);
  border: 1px dashed var(--viewer-border);
  border-radius: 10px;
  padding: 10px 14px;
}

.otp-display code {
  font-size: 1.1rem;
  font-weight: 700;
  letter-spacing: 0.06em;
}
</style>
