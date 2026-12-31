<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue';
import { useRoute } from 'vue-router';
import ActionButton from '../components/ActionButton.vue';
import LoadingScreen from '../components/LoadingScreen.vue';
import { toErrorMessage } from '../api';
import { openExternalLink } from '../discord';
import { useGuidePage } from '../queries/guides';
import { useSession } from '../queries/session';

// A guide is a web app of its own, shown in a frame. It may send two messages to this page (see
// Documentation/ActivityGuides.md): `guide:open-link`, because Discord blocks plain links, and
// `guide:expired`, when its requests are refused because it was open for too long.
const route = useRoute();
const { me } = useSession();
const key = computed(() => String(route.params.key));
const name = computed(() => me.value?.guides.find((guide) => guide.key === key.value)?.name);
const { data: address, error, isFetching, refetch } = useGuidePage(key);

const frame = ref<HTMLIFrameElement | null>(null);
/** Where the reader was in the guide when it expired, to continue there. */
const place = ref('');

async function onMessage(event: MessageEvent): Promise<void> {
  const page = frame.value?.contentWindow;
  if (!page || event.source !== page || event.origin !== window.location.origin) {
    return;
  }

  const message = event.data as { type?: unknown; url?: unknown } | null;
  if (message?.type === 'guide:open-link' && typeof message.url === 'string') {
    if (URL.canParse(message.url) && new URL(message.url).protocol === 'https:') {
      await openExternalLink(message.url);
    }
  } else if (message?.type === 'guide:expired' && !isFetching.value) {
    place.value = page.location.hash;
    await refetch();
  }
}

onMounted(() => window.addEventListener('message', onMessage));
onBeforeUnmount(() => window.removeEventListener('message', onMessage));
</script>

<template>
  <LoadingScreen v-if="isFetching" message="Opening the guide…" data-testid="guide-loading" />

  <div v-else-if="error" class="screen-message error" data-testid="guide-error">
    <p>⚠️ {{ toErrorMessage(error, 'The guide could not be opened.') }}</p>
    <ActionButton data-testid="guide-retry" @click="refetch()">Try again</ActionButton>
  </div>

  <iframe
    v-else-if="address"
    ref="frame"
    class="guide-frame"
    :src="address + place"
    :title="name"
    data-testid="guide-frame"
  />
</template>

<style scoped>
.guide-frame {
  flex: 1;
  width: 100%;
  min-height: 0;
  border: 0;
  border-radius: 12px;
}
</style>
