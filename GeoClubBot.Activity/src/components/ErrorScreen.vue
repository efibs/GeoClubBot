<script setup lang="ts">
import { ref } from 'vue';
import ActionButton from './ActionButton.vue';
import { restartDashboard } from '../restart';

// A full-height centered error state. Used when a tab can't load anything at all (as opposed to the
// inline ErrorBanner shown when there's already data on screen). Its button starts the whole dashboard
// over, which also signs in again. Attributes fall through.
defineProps<{ message: string }>();

// The old page stays up until the reload arrives, so further clicks are ignored from the first one on.
const restarting = ref(false);

function tryAgain(): void {
  if (restarting.value) {
    return;
  }
  restarting.value = true;
  restartDashboard();
}
</script>

<template>
  <div class="screen-message error">
    <p>⚠️ {{ message }}</p>
    <ActionButton :busy="restarting" data-testid="try-again" @click="tryAgain">
      Try again
    </ActionButton>
  </div>
</template>
