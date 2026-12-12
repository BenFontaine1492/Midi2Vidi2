<script setup lang="ts">
// A slim preview bar for pages that need the room for their own work (Mixer): a small player, the preview window
// and status, auto-preview and the render buttons.
import { ref, watch } from 'vue';
import { mdiPause, mdiPlay } from '@mdi/js';
import { useRenderStatus } from '../lib/renderStatus';
import { usePreviewPlayback } from '../lib/previewPlayback';
import { cancelRender, previewSeconds, previewWindowText, song, startRender, state } from '../store';

const { running, fraction, statusText, statusClass } = useRenderStatus();
const player = ref<HTMLVideoElement>();
const playing = ref(false);
usePreviewPlayback(player, false);

function toggle() {
  const video = player.value;
  if (!video) return;
  if (video.paused) video.play().catch(() => { }); else video.pause();
}

// Let go of the file before a new render replaces it.
watch(() => state.releaseCounter, () => {
  const video = player.value;
  if (!video) return;
  video.pause();
  video.removeAttribute('src');
  video.load();
});
</script>

<template>
  <div class="strip-bar">
    <div class="thumb" @click="toggle">
      <video v-if="state.result" ref="player" :key="state.result.url" :src="state.result.url"
        @play="playing = true" @pause="playing = false" @ended="playing = false" />
      <span v-else class="faint small">{{ running ? 'Rendering…' : 'No preview yet' }}</span>
    </div>
    <button class="play" :disabled="!state.result" :aria-label="playing ? 'Pause preview' : 'Play preview'" @click="toggle">
      <v-icon :icon="playing ? mdiPause : mdiPlay" size="16" />
    </button>
    <div class="text">
      <span class="mono">{{ previewWindowText }}</span>
      <span class="small text-truncate" :class="statusClass" :title="statusText">{{ statusText }}</span>
      <v-progress-linear v-if="running" :model-value="fraction * 100" height="3" />
    </div>
    <span class="spacer" />
    <label class="check"><input v-model="state.autoPreview" type="checkbox"> Auto-preview</label>
    <v-btn v-if="running" variant="text" color="error" @click="cancelRender">Cancel</v-btn>
    <v-btn color="primary" variant="flat" height="44" :disabled="!song" @click="startRender(true)">Preview {{ previewSeconds }} s</v-btn>
    <v-btn height="44" :disabled="!song || (running && state.status?.mode === 'full')" @click="startRender(false)">
      Render full video
    </v-btn>
  </div>
</template>

<style scoped>
.strip-bar {
  display: flex; flex-wrap: wrap; align-items: center; gap: 16px; padding: 12px 16px;
  border-bottom: 1px solid var(--m-line);
}
.thumb {
  width: 192px; aspect-ratio: 16 / 9; background: #000; border: 1px solid var(--m-line); border-radius: 3px;
  overflow: hidden; display: flex; align-items: center; justify-content: center; cursor: pointer;
}
.thumb video { width: 100%; height: 100%; object-fit: contain; display: block; }
.play {
  width: 44px; height: 44px; border-radius: 50%; border: 1px solid var(--m-line-strong); background: var(--m-field);
  color: var(--m-text); display: grid; place-items: center; cursor: pointer;
}
.play:disabled { color: var(--m-faint); cursor: default; }
.text { display: flex; flex-direction: column; gap: 4px; min-width: 0; max-width: 420px; }
.small { font-size: 12px; }
.spacer { flex: 1; }
.check { display: flex; align-items: center; gap: 8px; color: #b9bbc1; cursor: pointer; }
.check input { accent-color: var(--m-accent); width: 16px; height: 16px; margin: 0; }
</style>
