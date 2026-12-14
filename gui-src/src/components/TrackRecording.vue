<script setup lang="ts">
// Which recording a track plays from: "auto" (the recording of its instrument family, else the default) or one chosen
// by hand, and how well that recording covers the notes the track plays.
import { computed } from 'vue';
import { noteName } from '../lib/music';
import { type Track, loadTimestamps, recordingFacts, settings, state, trackRecording, trackSettings } from '../store';

const props = defineProps<{ track: Track }>();

const s = computed(() => trackSettings(props.track.index));
const resolved = computed(() => trackRecording(props.track));

/** What "auto" picks for this track. */
const autoPick = computed(() =>
  state.recordings.find(r => r.instrument && r.instrument === props.track.family) || state.recordings[0]);

const items = computed(() => [
  { title: `Auto: ${autoPick.value?.name ?? 'none'}`, value: 'auto', subtitle: autoPick.value?.videoPath },
  ...state.recordings.map(r => ({ title: r.name, value: r.id, subtitle: r.videoPath || 'no video yet' })),
]);

/** A recording that was removed counts as auto. */
const choice = computed({
  get: () => state.recordings.some(r => r.id === s.value.recording) ? s.value.recording : 'auto',
  set: value => { s.value.recording = value; },
});

const stateText = computed(() => resolved.value.auto ? `auto · ${resolved.value.reason}` : 'by hand');

/**
 * The track's notes (after transposing) against the recording: notes outside its range are moved by octaves (as the
 * render does), and notes that land on a recorded note without a start time are counted per note.
 */
const coverage = computed(() => {
  const recording = resolved.value.recording;
  if (!recording) return null;
  const facts = recordingFacts(recording);
  if (!facts.count || facts.error) return { facts, ready: false } as const;
  const shift = Math.round(Number(settings().transpose) || 0) + Math.round(Number(s.value.transpose) || 0);
  const missing = new Set(facts.missing);
  const missingCounts = new Map<number, number>();
  let low = 127, high = 0, moved = 0, unplayable = 0;
  for (const note of props.track.notes) {
    const pitch = Math.min(127, Math.max(0, note[2] + shift));
    if (pitch < low) low = pitch;
    if (pitch > high) high = pitch;
    let played = pitch;
    while (played < facts.low) played += 12;
    while (played > facts.high) played -= 12;
    if (played < facts.low) { unplayable++; continue; }
    if (played !== pitch) moved++;
    if (missing.has(played)) missingCounts.set(played, (missingCounts.get(played) || 0) + 1);
  }
  if (low > high) return { facts, ready: false } as const;
  const from = Math.min(low, facts.low) - 1;
  const span = Math.max(high, facts.high) + 1 - from;
  const percent = (pitch: number) => `${((pitch - from) / span) * 100}%`;
  const width = (a: number, b: number) => `${((b - a + 1) / span) * 100}%`;
  return {
    facts, ready: true, low, high, moved, unplayable,
    missing: [...missingCounts.entries()].sort((a, b) => b[1] - a[1]),
    bar: {
      recording: { left: percent(facts.low), width: width(facts.low, facts.high) },
      track: { left: percent(low), width: width(low, high) },
      gaps: [...missingCounts.keys()].map(pitch => percent(pitch)),
      labels: [noteName(from + 1), noteName(from + span - 1)],
    },
  } as const;
});

/** The recording is not ready, or some notes of this track will not sound right. */
const warn = computed(() => {
  const c = coverage.value;
  return !!c && (!c.ready || c.missing.length > 0 || c.unplayable > 0);
});

function openRecording() {
  const recording = resolved.value.recording;
  if (!recording) return;
  // Unsaved timestamps of another recording stay open; the page shows them.
  if (!state.timestamps.dirty && state.selectedRecording !== recording.id) {
    state.selectedRecording = recording.id;
    loadTimestamps(true);
  }
  state.page = 'recording';
}
</script>

<template>
  <div class="track-recording" :class="{ warn }">
    <div class="label-row">
      <span>Recording</span>
      <span class="muted">
        {{ stateText }}
        <a v-if="!resolved.auto" href="#" title="Back to the recording of its instrument" @click.prevent="choice = 'auto'">reset</a>
      </span>
    </div>
    <v-select v-model="choice" :items="items" item-title="title" item-value="value" aria-label="Recording for this track">
      <template #item="{ props: item, item: entry }">
        <v-list-item v-bind="item" :subtitle="entry.raw.subtitle" />
      </template>
    </v-select>

    <template v-if="coverage?.ready">
      <div class="bar" aria-hidden="true">
        <span class="recorded" :style="coverage.bar.recording" />
        <span class="played" :style="{ ...coverage.bar.track, background: track.color }" />
        <span v-for="left in coverage.bar.gaps" :key="left" class="gap" :style="{ left }" />
      </div>
      <div class="mono bar-labels"><span>{{ coverage.bar.labels[0] }}</span><span>{{ coverage.bar.labels[1] }}</span></div>
      <p class="facts">
        Plays <span class="mono">{{ noteName(coverage.low) }}–{{ noteName(coverage.high) }}</span>,
        the recording has <span class="mono">{{ noteName(coverage.facts.low) }}–{{ noteName(coverage.facts.high) }}</span>.
        <template v-if="coverage.moved">{{ coverage.moved.toLocaleString() }} notes outside it are moved by octaves.</template>
        <template v-if="!coverage.moved && !coverage.missing.length && !coverage.unplayable"><span class="good">Every note is covered.</span></template>
        <span v-for="[pitch, count] in coverage.missing.slice(0, 3)" :key="pitch" class="accent">
          {{ noteName(pitch) }} has no start time yet (played {{ count.toLocaleString() }}×).
        </span>
        <span v-if="coverage.missing.length > 3" class="accent">{{ coverage.missing.length - 3 }} more notes have no start time.</span>
        <span v-if="coverage.unplayable" class="accent">{{ coverage.unplayable.toLocaleString() }} notes have no recording at all.</span>
        <a href="#" @click.prevent="openRecording">Open on the Recordings page</a>
      </p>
    </template>
    <p v-else-if="coverage" class="facts">
      <span class="accent">{{ coverage.facts.text }}.</span>
      <a href="#" @click.prevent="openRecording">Open on the Recordings page</a>
    </p>
  </div>
</template>

<style scoped>
.track-recording { display: flex; flex-direction: column; gap: 8px; border: 1px solid var(--m-line); border-radius: 4px; padding: 10px 12px; }
.track-recording.warn { border-color: var(--m-accent); }
.label-row { display: flex; justify-content: space-between; gap: 8px; }
a { color: var(--m-accent); margin-left: 4px; }
.bar { position: relative; height: 16px; background: var(--m-bg); border-radius: 2px; }
.bar > span { position: absolute; }
.recorded { top: 0; bottom: 0; background: var(--m-line-strong); border-radius: 2px; }
.played { top: 6px; height: 4px; border-radius: 2px; }
.gap { top: 2px; bottom: 2px; width: 3px; margin-left: -1px; background: var(--m-bad); }
.bar-labels { display: flex; justify-content: space-between; font-size: 11px; color: var(--m-muted); margin-top: -4px; }
.facts { margin: 0; font-size: 12px; line-height: 1.5; color: var(--m-muted); }
.facts .mono { color: var(--m-text); }
</style>
