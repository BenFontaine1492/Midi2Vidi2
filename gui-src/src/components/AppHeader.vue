<script setup lang="ts">
// One bar: logo, song choice, upload, the page tabs and facts about the song; a thin loading bar below it.
import { computed, ref } from 'vue';
import { mdiPlus } from '@mdi/js';
import { formatShortTime } from '../lib/music';
import { type Page, openSong, recordingsAttention, song, songLength, state, uploadMidi, usableTracks } from '../store';

const fileInput = ref<HTMLInputElement>();

const PAGES: { value: Page; title: string }[] = [
  { value: 'arrange', title: 'Arrange' },
  { value: 'mixer', title: 'Mixer' },
  { value: 'sound', title: 'Sound' },
  { value: 'video', title: 'Video' },
  { value: 'recording', title: 'Recordings' },
  { value: 'output', title: 'Output' },
];

const songInfo = computed(() => {
  if (!song.value) return '';
  const bpm = Math.round(song.value.initialBpm * 100) / 100;
  return `${usableTracks.value.length} tracks · ${bpm} BPM · ${formatShortTime(songLength.value)}`;
});

const renderPercent = computed(() =>
  state.status?.state === 'running' && state.status.mode === 'full'
    ? Math.round((state.status.progress?.fraction ?? 0) * 100) : null);

const fileName = (path: string) => path.replace(/^.*[\\/]/, '');

async function onFile() {
  const file = fileInput.value?.files?.[0];
  if (fileInput.value) fileInput.value.value = '';
  if (file) await uploadMidi(file);
}
</script>

<template>
  <header class="app-header">
    <div class="bar">
      <span class="logo">Midi2Vidi<span class="accent">2</span></span>
      <v-autocomplete :model-value="state.songPath || null" :items="state.files" :item-title="fileName"
        placeholder="Choose a MIDI file" class="song-select" auto-select-first
        @update:model-value="(path: string | null) => path && path !== state.songPath && openSong(path)">
        <template #item="{ props: item, item: entry }">
          <v-list-item v-bind="item" :subtitle="entry.raw !== fileName(entry.raw) ? entry.raw : undefined" />
        </template>
      </v-autocomplete>
      <v-btn :prepend-icon="mdiPlus" height="40" @click="fileInput?.click()">Add MIDI file</v-btn>
      <input ref="fileInput" type="file" accept=".mid,.midi" hidden @change="onFile">
      <nav class="tabs" aria-label="Pages">
        <a v-for="page in PAGES" :key="page.value" href="#" :aria-current="state.page === page.value ? 'page' : undefined"
          :class="{ active: state.page === page.value }" @click.prevent="state.page = page.value">
          {{ page.title }}
          <span v-if="page.value === 'output' && renderPercent !== null" class="mono badge">{{ renderPercent }} %</span>
          <span v-if="page.value === 'recording' && recordingsAttention.length" class="dot"
            :title="recordingsAttention.map(entry => `${entry.recording.name}: ${entry.facts.text}`).join('\n')" />
        </a>
      </nav>
      <span class="spacer" />
      <span v-if="state.songError" class="bad text-truncate info" :title="state.songError">{{ state.songError }}</span>
      <span v-else class="mono muted info text-truncate">{{ state.loading ? state.loading.text : songInfo }}</span>
    </div>
    <v-progress-linear v-if="state.loading" :model-value="(state.loading.fraction ?? 0) * 100"
      :indeterminate="state.loading.fraction === null" height="2" class="loading" />
  </header>
</template>

<style scoped>
.app-header { position: relative; background: var(--m-panel); border-bottom: 1px solid var(--m-line); }
.bar { display: flex; flex-wrap: wrap; align-items: center; gap: 16px; padding: 0 16px; min-height: 52px; }
.logo { font-weight: 600; font-size: 15px; letter-spacing: 0.02em; white-space: nowrap; }
.song-select { flex: 0 1 300px; min-width: 200px; }
.tabs { display: flex; align-self: stretch; }
.tabs a {
  display: flex; align-items: center; gap: 6px; padding: 0 14px; color: var(--m-muted); text-decoration: none;
  border-bottom: 2px solid transparent; margin-bottom: -1px;
}
.tabs a:hover { color: var(--m-text); }
.tabs a.active { color: var(--m-text); border-bottom-color: var(--m-accent); font-weight: 500; }
.spacer { flex: 1; }
.info { font-size: 12px; max-width: 420px; }
.badge { font-size: 11px; color: var(--m-accent); }
.dot { width: 6px; height: 6px; border-radius: 50%; background: var(--m-accent); }
.loading { position: absolute; left: 0; right: 0; bottom: -1px; }
</style>
