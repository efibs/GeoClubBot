<script setup lang="ts">
import { computed, ref, useId, watch } from 'vue';
import type { BoardDto, BoardTileDto, ClaimState, MissionBoardDto } from '../types';
import FactRow from './FactRow.vue';
import { formatRelative } from '../format';

const props = defineProps<{ board: MissionBoardDto }>();

// Only the current board can be claimed on; cleared boards are summarised and later ones locked.
const currentBoard = computed<BoardDto | undefined>(() =>
  props.board.allBoardsCleared
    ? undefined
    : props.board.boards.find((b) => b.number === props.board.currentBoardNumber),
);

const openClaims = computed(() =>
  props.board.boards
    .flatMap((b) => b.tiles)
    .filter((t) => t.state === 'claimed')
    .sort((a, b) => (a.claimedAt ?? '').localeCompare(b.claimedAt ?? '')),
);

const freeMissions = computed(
  () => currentBoard.value?.tiles.filter((t) => t.state === 'free') ?? [],
);

// The tapped tile, kept by mission id so its details follow the mission through a refresh.
const detailsId = useId();
const selectedId = ref<string | null>(null);
const selectedTile = computed(() =>
  currentBoard.value?.tiles.find((t) => t.missionId === selectedId.value),
);

// The next board or a new week took the mission away: forget it, so it can't reopen by itself.
watch(selectedTile, (tile) => {
  if (!tile) selectedId.value = null;
});

function toggleTile(tile: BoardTileDto): void {
  selectedId.value = selectedId.value === tile.missionId ? null : tile.missionId;
}

const totals = computed(() => {
  const tiles = props.board.boards.flatMap((b) => b.tiles);
  return { done: tiles.filter((t) => t.state === 'completed').length, all: tiles.length };
});

const claimStateText: Record<ClaimState, string> = {
  ClaimAvailable: 'You can claim a mission now',
  HoldingOpenMission: 'Finish your open mission (or request help)',
  ClaimedThisCycle: 'Daily claim used — next one after the reset',
  NoneFree: 'No mission is free right now',
};

function boardStatus(board: BoardDto): string {
  if (board.clearedAt) return 'cleared';
  return board.number === props.board.currentBoardNumber && !props.board.allBoardsCleared
    ? 'current'
    : 'locked';
}

function holderText(tile: BoardTileDto): string {
  if (tile.state === 'free') return 'Free to claim';
  const who = tile.claimedByViewer ? 'you' : (tile.claimerNickname ?? '?');
  return `${tile.state === 'completed' ? 'Finished' : 'Claimed'} by ${who}`;
}

// Only an open mission still needs help.
function needsHelp(tile: BoardTileDto): boolean {
  return tile.state === 'claimed' && tile.helpRequested;
}

function tileTitle(tile: BoardTileDto): string {
  const help = needsHelp(tile) ? ' · help requested' : '';
  return `${tile.title} (${tile.currentProgress}/${tile.targetProgress}) — ${holderText(tile)}${help}`;
}
</script>

<template>
  <section class="panel board-panel" data-testid="board-panel">
    <h2 class="panel-title">🗺️ Mission board</h2>

    <p class="stat-caption">
      {{ totals.done }} / {{ totals.all }} missions done · week ends
      {{ formatRelative(board.periodEnd) }} · daily claims reset
      {{ formatRelative(board.claimCycleEnd) }}
    </p>

    <ul class="board-list" data-testid="board-list">
      <li
        v-for="b in board.boards"
        :key="b.number"
        class="board-chip"
        :class="boardStatus(b)"
        :data-testid="`board-${b.number}`"
      >
        <span>{{
          boardStatus(b) === 'cleared' ? '✅' : boardStatus(b) === 'current' ? '▶️' : '🔒'
        }}</span>
        <span>Board {{ b.number }}</span>
        <span class="chip-count">{{ b.completedCount }}/{{ b.tiles.length }}</span>
      </li>
    </ul>

    <p v-if="board.allBoardsCleared" class="empty-state" data-testid="board-all-cleared">
      🎉 Every board is cleared this week.
    </p>

    <div
      v-else-if="currentBoard"
      class="tile-grid"
      :style="{ gridTemplateColumns: `repeat(${currentBoard.size}, 1fr)` }"
      data-testid="tile-grid"
    >
      <!-- State is shown by the mark as well as the colour, never by colour alone. -->
      <button
        v-for="tile in currentBoard.tiles"
        :key="tile.missionId"
        type="button"
        class="tile"
        :class="[
          tile.state,
          {
            mine: tile.claimedByViewer,
            helped: tile.helpedByViewer,
            selected: tile.missionId === selectedTile?.missionId,
          },
        ]"
        :title="tileTitle(tile)"
        :aria-label="tileTitle(tile)"
        :aria-expanded="tile.missionId === selectedTile?.missionId"
        :aria-controls="tile.missionId === selectedTile?.missionId ? detailsId : undefined"
        :data-testid="`tile-${tile.state}`"
        @click="toggleTile(tile)"
      >
        <span class="tile-mark">
          {{
            tile.state === 'completed'
              ? '✓'
              : tile.state === 'claimed'
                ? tile.helpRequested
                  ? '🆘'
                  : '●'
                : ''
          }}
        </span>
      </button>
    </div>

    <div v-if="selectedTile" :id="detailsId" class="tile-details" data-testid="tile-details">
      <p class="tile-details-title">{{ selectedTile.title }}</p>
      <FactRow label="Progress">
        {{ selectedTile.currentProgress }}/{{ selectedTile.targetProgress }}
      </FactRow>
      <FactRow label="Status">{{ holderText(selectedTile) }}</FactRow>
      <FactRow v-if="selectedTile.state === 'claimed' && selectedTile.claimedAt" label="Claimed">
        {{ formatRelative(selectedTile.claimedAt) }}
      </FactRow>
      <FactRow v-if="needsHelp(selectedTile)" label="Help">🆘 requested</FactRow>
    </div>

    <template v-if="board.viewer">
      <h3 class="subheading">You</h3>
      <p class="viewer-state" data-testid="board-viewer-state">
        {{ claimStateText[board.viewer.claimState] }}
      </p>
      <p class="stat-caption">
        {{ board.viewer.completedThisWeek }} of your {{ board.viewer.claimsThisWeek }} claim(s)
        finished this week · helped out on {{ board.viewer.helpedThisWeek }} (unverified)
      </p>
    </template>

    <template v-if="freeMissions.length > 0">
      <h3 class="subheading">Free missions</h3>
      <ul class="rows" data-testid="free-missions">
        <li v-for="tile in freeMissions" :key="tile.missionId" class="row row-no-rank">
          <span class="name free-name">{{ tile.title }}</span>
          <span class="value">{{ tile.currentProgress }}/{{ tile.targetProgress }}</span>
        </li>
      </ul>
    </template>

    <template v-if="openClaims.length > 0">
      <h3 class="subheading">Open missions</h3>
      <ul class="rows" data-testid="open-claims">
        <li
          v-for="tile in openClaims"
          :key="tile.missionId"
          class="row"
          :class="{ 'is-viewer': tile.claimedByViewer }"
        >
          <span class="rank">{{ tile.helpRequested ? '🆘' : '⏳' }}</span>
          <span class="name">{{ tile.claimerNickname ?? '?' }} — {{ tile.title }}</span>
          <span class="value">{{ tile.currentProgress }}/{{ tile.targetProgress }}</span>
          <span v-if="tile.claimedAt" class="sub"
            >claimed {{ formatRelative(tile.claimedAt) }}</span
          >
        </li>
      </ul>
    </template>
  </section>
</template>

<style scoped>
.board-panel {
  grid-column: 1 / -1;
}

.board-list {
  list-style: none;
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  margin: 12px 0;
  padding: 0;
}

.board-chip {
  display: flex;
  gap: 6px;
  align-items: center;
  padding: 5px 10px;
  border-radius: 999px;
  background: var(--bg-row);
  border: 1px solid transparent;
  font-size: 0.85rem;
}

.board-chip.current {
  border-color: var(--viewer-border);
}

.board-chip.locked {
  opacity: 0.55;
}

.chip-count {
  color: var(--text-muted);
}

.tile-grid {
  display: grid;
  gap: 6px;
  max-width: 360px;
  margin: 8px 0 4px;
}

.tile {
  aspect-ratio: 1;
  border-radius: 8px;
  background: var(--bg-row);
  border: 1px solid var(--border);
  display: flex;
  align-items: center;
  justify-content: center;
  min-width: 0;
  padding: 0;
  color: inherit;
  font: inherit;
  cursor: pointer;
}

.tile.completed {
  background: var(--viewer);
  border-color: var(--viewer-border);
}

.tile.claimed {
  border-color: var(--viewer-border);
  border-style: dashed;
}

.tile.mine {
  outline: 2px solid var(--viewer-border);
}

/* Drawn inside the tile, so it shows next to the outline of the viewer's own mission. */
.tile.selected {
  box-shadow: inset 0 0 0 3px var(--accent);
}

.tile:focus-visible {
  outline: 2px solid var(--text);
  outline-offset: 2px;
}

.tile-details {
  max-width: 360px;
  margin-top: 10px;
  padding: 9px 12px 2px;
  background: var(--bg-row);
  border-radius: 10px;
}

.tile-details-title {
  margin: 0;
  font-weight: 700;
}

/* A free mission is picked by its name, so a long one wraps instead of being cut off. */
.free-name {
  white-space: normal;
}

.tile-mark {
  font-weight: 700;
}

.subheading {
  margin: 16px 0 6px;
  font-size: 0.95rem;
}

.viewer-state {
  margin: 0;
  font-weight: 600;
}
</style>
