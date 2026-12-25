<script setup lang="ts">
// The controls above a list built with useMemberList: the name filter and, when the list hides
// entries by default (`hiddenLabel` given), the switch that shows them.
const filter = defineModel<string>({ required: true });
const showHidden = defineModel<boolean>('showHidden', { default: false });

defineProps<{
  /** Prefix of the test ids: `<name>-filter` and `<name>-show-hidden`. */
  name: string;
  /** What the filter field is for, read out by screen readers. */
  label: string;
  placeholder: string;
  hiddenLabel?: string;
}>();
</script>

<template>
  <div class="list-filter">
    <input
      v-model="filter"
      type="search"
      class="field-input filter-input"
      :placeholder="placeholder"
      :aria-label="label"
      :data-testid="`${name}-filter`"
    />
    <label v-if="hiddenLabel" class="show-hidden">
      <input v-model="showHidden" type="checkbox" :data-testid="`${name}-show-hidden`" />
      {{ hiddenLabel }}
    </label>
  </div>
</template>

<style scoped>
.list-filter {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px 16px;
  margin-bottom: 10px;
}

.filter-input {
  flex: 1 1 220px;
  max-width: 420px;
}

.show-hidden {
  display: flex;
  align-items: center;
  gap: 6px;
  color: var(--text-muted);
  font-size: 0.9rem;
  cursor: pointer;
}
</style>
