<script setup lang="ts">
import { ref } from 'vue';
import type { ChallengeResultDto } from '../types';
import { rankBadge } from '../format';
import { openExternalLink } from '../discord';

defineProps<{
  challenges: ChallengeResultDto[];
  viewerNickname: string | null;
}>();

// The link that could not be opened, shown so the member can still copy it.
const failedUrl = ref<string | null>(null);

async function onPlay(url: string): Promise<void> {
  failedUrl.value = null;
  try {
    await openExternalLink(url);
  } catch {
    failedUrl.value = url;
  }
}
</script>

<template>
  <section class="panel" data-testid="challenge-panel">
    <h2 class="panel-title">🎯 Challenge Standings</h2>
    <p v-if="challenges.length === 0" class="empty-state" data-testid="challenge-empty">
      No active challenges right now.
    </p>
    <div v-else class="challenge-list">
      <div v-for="challenge in challenges" :key="challenge.difficulty" class="challenge-group">
        <div class="challenge-heading">
          <h3 class="challenge-difficulty">{{ challenge.difficulty }}</h3>
          <a
            v-if="challenge.playUrl"
            class="play-button"
            :href="challenge.playUrl"
            target="_blank"
            rel="noopener"
            :aria-label="`Play the ${challenge.difficulty} challenge`"
            data-testid="challenge-play"
            @click.prevent="onPlay(challenge.playUrl)"
          >
            Play
          </a>
        </div>
        <p
          v-if="failedUrl && failedUrl === challenge.playUrl"
          class="stat-caption play-failed"
          role="alert"
          data-testid="challenge-play-failed"
        >
          Couldn't open the challenge. Copy this link into your browser: {{ failedUrl }}
        </p>
        <p v-if="challenge.players.length === 0" class="empty-state small">No entries yet.</p>
        <ol v-else class="rows">
          <li
            v-for="player in challenge.players"
            :key="player.nickname"
            class="row"
            :class="{ 'is-viewer': player.nickname === viewerNickname }"
          >
            <span class="rank" :class="{ medal: player.rank <= 3 }">{{
              rankBadge(player.rank)
            }}</span>
            <span class="name">{{ player.nickname }}</span>
            <span class="value">{{ player.totalScore }}</span>
            <span class="sub">{{ player.totalDistance }}</span>
          </li>
        </ol>
      </div>
    </div>
  </section>
</template>

<style scoped>
.challenge-list {
  display: flex;
  flex-direction: column;
  gap: 16px;
}

.challenge-heading {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  margin-bottom: 8px;
}

/* A link that looks like a small ActionButton. */
.play-button {
  flex-shrink: 0;
  background: linear-gradient(135deg, var(--accent), var(--accent-strong));
  color: #fff;
  border-radius: 10px;
  padding: 4px 10px;
  font-size: 0.8rem;
  font-weight: 600;
  text-decoration: none;
}

.play-failed {
  margin-bottom: 8px;
  overflow-wrap: anywhere;
}

.challenge-difficulty {
  margin: 0;
  font-size: 0.95rem;
  color: var(--accent-strong);
  text-transform: uppercase;
  letter-spacing: 0.05em;
}
</style>
