<script setup lang="ts">
// All tracks of the song: tick to use, click to open its settings.
import { computed } from 'vue';
import { isEnvelopeOff } from '../lib/instruments';
import { parseExclusions } from '../lib/music';
import { mdiVideoOutline } from '@mdi/js';
import {
  type Track, recordingFacts, selectTrack, song, state, trackRecording, trackSettings, usableTracks, usedTracks,
} from '../store';
import TrackName from './TrackName.vue';

const listed = computed(() => song.value ? song.value.tracks.filter(t => !t.hidden) : []);
const hiddenCount = computed(() => song.value ? song.value.tracks.filter(t => t.hidden).length : 0);

const allState = computed(() => {
  const used = usedTracks.value.length;
  return { all: used > 0 && used === usableTracks.value.length, some: used > 0 && used < usableTracks.value.length };
});

function useAll(on: boolean | null) {
  for (const track of usableTracks.value) trackSettings(track.index).use = !!on;
}

/** Second line of a row: notes, range and what was changed, e.g. "1 204 notes · E3..E6 · +12 st". */
function meta(track: Track) {
  if (track.noteCount === 0) return { text: track.drumNotes ? `${track.drumNotes} drum hits · drums are off` : 'no notes', bad: false };
  const s = trackSettings(track.index);
  const parts = [track.drumOnly ? `${track.noteCount.toLocaleString()} hits · channel 10` : `${track.noteCount.toLocaleString()} notes · ${track.range}`];
  if (s.hidePicture) parts.push('sound only');
  if (s.volumeEdited && Number(s.volume) !== 1) parts.push(`vol ${Number(s.volume).toFixed(2)}`);
  if (Number(s.transpose)) parts.push(`${s.transpose > 0 ? '+' : ''}${s.transpose} st`);
  const exclusionsBad = (s.exclude || '').trim() && parseExclusions(s.exclude) === null;
  if ((s.exclude || '').trim()) parts.push(exclusionsBad ? 'invalid exclude notes' : `without ${s.exclude.trim()}`);
  if (s.envelopeEdited && !isEnvelopeOff(s)) parts.push('own shape');
  return { text: parts.join(' · '), bad: !!exclusionsBad };
}

/** Which recording plays the track; only shown once there is more than one recording to choose from. */
function recordingLine(track: Track) {
  if (state.recordings.length < 2 || track.drumOnly || track.noteCount === 0) return null;
  const { recording, auto } = trackRecording(track);
  if (!recording) return null;
  return { text: `${recording.name}${auto ? ' · auto' : ''}`, ok: recordingFacts(recording).ok };
}

function onRowClick(track: Track) {
  if (track.noteCount === 0) return;
  selectTrack(state.settings?.selectedTrack === track.index ? null : track.index);
}
</script>

<template>
  <div class="track-list">
    <div class="head">
      <v-checkbox-btn :model-value="allState.all" :indeterminate="allState.some" density="compact" class="flex-grow-0"
        aria-label="Use all tracks" title="Use all tracks" @update:model-value="useAll" />
      <span class="overline">Tracks</span>
      <span class="spacer" />
      <span class="mono overline">{{ usedTracks.length }} of {{ usableTracks.length }} used</span>
    </div>
    <div v-for="track in listed" :key="track.index" class="row"
      :class="{ empty: track.noteCount === 0, selected: state.settings?.selectedTrack === track.index }"
      @click="onRowClick(track)">
      <span class="check" @click.stop>
        <v-checkbox-btn v-if="track.noteCount > 0" v-model="trackSettings(track.index).use" density="compact"
          aria-label="Use this track" />
      </span>
      <span class="bar" :style="{ background: track.color }" />
      <span class="text">
        <TrackName :track="track" :swatch="false" class="name" />
        <span class="mono meta" :class="{ bad: meta(track).bad }">{{ meta(track).text }}</span>
        <span v-if="recordingLine(track)" class="recording" :class="{ accent: !recordingLine(track)!.ok }"
          title="The recording this track plays from">
          <v-icon :icon="mdiVideoOutline" size="13" />{{ recordingLine(track)!.text }}
        </span>
      </span>
    </div>
    <p v-if="hiddenCount" class="hint">
      {{ hiddenCount === 1 ? '1 unnamed track exists which contains no notes.' : `${hiddenCount} unnamed tracks exist which contain no notes.` }}
    </p>
    <p class="hint">
      The icon after a name shows how the instrument was identified: tag = by its name, keys = by its MIDI
      instrument, steps = by pitch. Hover it for details.
    </p>
  </div>
</template>

<style scoped>
.head { display: flex; align-items: center; gap: 6px; padding: 8px 16px 6px 8px; }
.spacer { flex: 1; }
.row {
  display: flex; align-items: center; gap: 8px; padding: 6px 16px 6px 8px; min-height: 48px;
  cursor: pointer; box-sizing: border-box;
}
.row:hover { background: rgba(255, 255, 255, 0.03); }
.row.selected { background: var(--m-field); }
.row.empty { cursor: default; opacity: 0.6; }
.check { flex: none; width: 32px; display: flex; justify-content: center; }
.bar { flex: none; width: 4px; align-self: stretch; border-radius: 2px; }
.text { display: flex; flex-direction: column; gap: 3px; min-width: 0; flex: 1; }
.name { font-weight: 500; }
.meta { font-size: 11px; color: var(--m-muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
.meta.bad { color: var(--m-bad); }
.recording {
  display: flex; align-items: center; gap: 4px; font-size: 11px; color: var(--m-muted);
  white-space: nowrap; overflow: hidden; text-overflow: ellipsis;
}
.recording.accent { color: var(--m-accent); }
.hint { margin: 10px 16px; color: var(--m-faint); font-size: 12px; line-height: 1.5; }
</style>
