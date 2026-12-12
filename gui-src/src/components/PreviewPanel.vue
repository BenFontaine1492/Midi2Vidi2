<script setup lang="ts">
// The player of the latest rendered preview or full video, with the render controls.
// compact: a small player beside the controls, for pages that need the room for their own settings.
import { ref, watch } from 'vue';
import { state } from '../store';
import RenderControls from './RenderControls.vue';
import { usePreviewPlayback } from '../lib/previewPlayback';

/** side: the player with the buttons in a column beside it (Arrange page). */
defineProps<{ compact?: boolean; side?: boolean }>();

const player = ref<HTMLVideoElement>();
usePreviewPlayback(player, true);

// Let go of the file before a new render replaces it (the server cannot overwrite a file that is being read).
watch(() => state.releaseCounter, () => {
  const video = player.value;
  if (!video) return;
  video.pause();
  video.removeAttribute('src');
  video.load();
});
</script>

<template>
  <div class="preview" :class="{ compact, side }">
    <div class="screen">
      <video v-if="state.result" ref="player" :key="state.result.url" :src="state.result.url" controls />
      <div v-else class="placeholder faint">
        {{ state.status?.state === 'running' ? 'Rendering…' : 'The preview appears here' }}
      </div>
    </div>
    <RenderControls :compact="compact" :vertical="side" class="controls" />
  </div>
</template>

<style scoped>
.preview { display: flex; flex-direction: column; gap: 10px; }
.screen {
  aspect-ratio: 16 / 9; background: #0a0a0b; border: 1px solid var(--m-line); border-radius: 3px;
  display: flex; align-items: center; justify-content: center; overflow: hidden;
}
.screen video { width: 100%; height: 100%; object-fit: contain; display: block; }
.placeholder { font-size: 13px; }
.preview.compact { flex-direction: row; align-items: center; gap: 16px; }
.preview.compact .screen { width: 240px; flex: none; }
.preview.compact .controls { flex: 1; }
/* Player and button column side by side at any width; the player grows with the screen. */
.preview.side { display: grid; grid-template-columns: minmax(0, 1fr) clamp(220px, 16vw, 320px); gap: 12px; }
.preview.side { min-height: 0; grid-template-rows: minmax(0, 1fr); }
.preview.side .screen { width: 100%; height: 100%; min-height: 180px; aspect-ratio: auto; }
.preview.side .controls { min-width: 0; }
</style>
