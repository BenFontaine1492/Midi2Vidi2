<script setup lang="ts">
// The name of a track with its colour, how its instrument was identified (icon with explanation on hover) and a
// drum tag when it has notes on the drum channel.
import { computed } from 'vue';
import { state, type Track } from '../store';

const props = defineProps<{ track: Track; swatch?: boolean }>();

const ICONS = {
  name: '<path d="M3 12V4h8l9 9-8 8z"/><circle cx="7.5" cy="8.5" r="1.5"/>',
  instrument: '<rect x="2" y="5" width="20" height="14" rx="1"/><path d="M7 5v9M12 5v9M17 5v9"/>',
  pitch: '<path d="M3 19h5v-5h5V9h5V4h3"/>',
};

const programTitle = computed(() =>
  `The file gives this track no name: it is named after its MIDI instrument (program ${(props.track.program ?? 0) + 1}).`);

const drum = computed(() => {
  const t = props.track;
  const drums = t.drumNotes || 0;
  if (drums === 0) return null;
  const includeDrums = state.settings?.includeDrums ?? true;
  const total = includeDrums ? t.noteCount : t.noteCount + drums;
  const mixed = drums < total;
  const title = (mixed ? `${drums} of ${total} notes are on the drum channel (10). ` : 'All notes are on the drum channel (10). ')
    + (includeDrums
      ? 'They are played with the drum kit and have no picture.'
      : 'They are ignored: turn on "Include drums" on the Sound page to hear them.');
  return { text: mixed ? 'drums + notes' : 'drums', title };
});
</script>

<template>
  <span class="track-name">
    <span v-if="swatch !== false" class="swatch" :style="{ background: track.color }" />
    <v-tooltip v-if="track.nameFromProgram" :text="programTitle">
      <template #activator="{ props: tip }">
        <span v-bind="tip" class="program-name text-truncate">{{ track.name }}</span>
      </template>
    </v-tooltip>
    <span v-else class="text-truncate" :title="track.name">{{ track.name }}</span>
    <v-tooltip v-if="drum" :text="drum.title">
      <template #activator="{ props: tip }">
        <span v-bind="tip" class="drum-tag">{{ drum.text }}</span>
      </template>
    </v-tooltip>
    <v-tooltip v-if="track.preset" :text="track.sourceText">
      <template #activator="{ props: tip }">
        <span v-bind="tip" class="source-icon" tabindex="0" role="img" :aria-label="track.sourceText">
          <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"
            aria-hidden="true" v-html="ICONS[track.preset.source]" />
        </span>
      </template>
    </v-tooltip>
  </span>
</template>

<style scoped>
.track-name { display: inline-flex; align-items: center; gap: 6px; min-width: 0; max-width: 100%; }
.swatch { flex: none; width: 10px; height: 10px; border-radius: 2px; }
.program-name { text-decoration: underline dotted var(--m-faint); text-underline-offset: 3px; cursor: help; }
.drum-tag {
  flex: none; font-size: 11px; line-height: 16px; padding: 0 5px; border-radius: 3px;
  border: 1px solid var(--m-line-strong); color: var(--m-muted); cursor: help;
}
.source-icon { flex: none; display: inline-flex; color: var(--m-faint); cursor: help; }
.source-icon:hover, .source-icon:focus-visible { color: var(--m-text); }
</style>
