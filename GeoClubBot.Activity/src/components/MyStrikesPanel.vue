<script setup lang="ts">
import { computed } from 'vue';
import PanelSection from './PanelSection.vue';
import FactRow from './FactRow.vue';
import { formatDate, formatExcuseDay, formatRelative, formatStrikeCount } from '../format';
import type { MyStrikesDto } from '../types';

const props = defineProps<{ own: MyStrikesDto }>();

const outOfStrikes = computed(() => props.own.strikes.length > props.own.maxNumStrikes);
</script>

<template>
  <PanelSection title="⚠️ My strikes and excuses" data-testid="my-strikes-panel">
    <p class="stat-value">{{ formatStrikeCount(own.strikes.length, own.maxNumStrikes) }}</p>
    <FactRow
      v-for="(strike, index) in own.strikes"
      :key="`strike-${index}`"
      :label="`Strike from ${formatDate(strike.givenAt)}`"
      data-testid="my-strike"
    >
      expires {{ formatDate(strike.expiresAt) }} ({{ formatRelative(strike.expiresAt) }})
    </FactRow>
    <p v-if="outOfStrikes" class="stat-caption" data-testid="out-of-strikes">
      You are out of strikes, which can cost you your place in the club. An admin decides that, so
      please talk to one if something kept you from playing.
    </p>

    <FactRow
      v-for="(excuse, index) in own.excuses"
      :key="`excuse-${index}`"
      label="Excused"
      data-testid="my-excuse"
    >
      {{ formatExcuseDay(excuse.from) }} → {{ formatExcuseDay(excuse.to) }}
    </FactRow>
    <p v-if="own.excuses.length === 0" class="stat-caption">No current or upcoming excuses.</p>
  </PanelSection>
</template>
