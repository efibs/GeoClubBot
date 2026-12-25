<script setup lang="ts">
import { useNotice } from '../composables/useNotice';

// The live region is always rendered: screen readers only announce what changes inside one.
const notice = useNotice();
</script>

<template>
  <div class="notice-region" role="status" data-testid="success-notice">
    <p v-if="notice" :key="notice.key" class="notice">✅ {{ notice.message }}</p>
  </div>
</template>

<style scoped>
.notice-region {
  position: fixed;
  inset: auto 0 20px;
  z-index: 90;
  display: flex;
  justify-content: center;
  padding: 0 20px;
  /* The buttons underneath stay clickable. */
  pointer-events: none;
}

.notice {
  margin: 0;
  max-width: 520px;
  background: var(--viewer);
  border: 1px solid var(--viewer-border);
  border-radius: 10px;
  padding: 10px 14px;
  box-shadow: 0 10px 30px rgba(0, 0, 0, 0.45);
  overflow-wrap: anywhere;
}
</style>
