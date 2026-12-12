<script setup lang="ts">
// How a track's instrument was identified, as an icon with the explanation on hover (drum icon for drum tracks).
import type { Track } from '../store';

defineProps<{ track: Track }>();

const ICONS = {
  name: '<path d="M3 12V4h8l9 9-8 8z"/><circle cx="7.5" cy="8.5" r="1.5"/>',
  instrument: '<rect x="2" y="5" width="20" height="14" rx="1"/><path d="M7 5v9M12 5v9M17 5v9"/>',
  pitch: '<path d="M3 19h5v-5h5V9h5V4h3"/>',
  drum: '<ellipse cx="12" cy="8" rx="9" ry="4"/><path d="M3 8v8c0 2.2 4 4 9 4s9-1.8 9-4V8"/>',
};
const DRUM_TEXT = 'Drum channel (10): played with the drum kit, heard without a picture.';
</script>

<template>
  <v-tooltip v-if="track.preset || track.drumOnly" :text="track.drumOnly ? DRUM_TEXT : track.sourceText">
    <template #activator="{ props: tip }">
      <span v-bind="tip" class="source-icon" tabindex="0" role="img" :aria-label="track.drumOnly ? DRUM_TEXT : track.sourceText">
        <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" aria-hidden="true"
          v-html="ICONS[track.drumOnly ? 'drum' : track.preset!.source]" />
      </span>
    </template>
  </v-tooltip>
  <span v-else class="source-icon" />
</template>

<style scoped>
.source-icon { display: inline-flex; align-items: center; justify-content: center; height: 16px; color: var(--m-muted); cursor: help; }
.source-icon:hover, .source-icon:focus-visible { color: var(--m-text); }
</style>
