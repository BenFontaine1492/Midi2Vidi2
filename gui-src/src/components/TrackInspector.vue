<script setup lang="ts">
// Settings of the selected track: volume, transpose, excluded notes, note shape and picture.
import { computed, ref } from 'vue';
import { mdiClose } from '@mdi/js';
import { ENVELOPE_OFF, type Envelope } from '../lib/instruments';
import { formatMilliseconds, parseExclusions } from '../lib/music';
import { resetHandChanges, selectTrack, selectedTrack, song, state, trackSettings } from '../store';
import EnvelopeGraph from './EnvelopeGraph.vue';
import TrackName from './TrackName.vue';
import TrackRecording from './TrackRecording.vue';

const track = selectedTrack;
const s = computed(() => track.value ? trackSettings(track.value.index) : null);
/**
 * columns: the settings in two columns with the note-shape sliders always open, so everything fits a short, wide
 * panel without scrolling (Mixer page).
 */
const props = defineProps<{ columns?: boolean }>();
const editShapeToggle = ref(false);
const editShape = computed(() => props.columns || editShapeToggle.value);

const excludeError = computed(() =>
  s.value && parseExclusions(s.value.exclude) === null ? 'Unknown note. Use names like G3, F#2 or Bb.' : '');

/** One line under the name: what the instrument was recognised as, and from what. */
const recognised = computed(() => {
  const t = track.value;
  if (!t) return '';
  if (t.drumOnly) return 'Drum channel: played with the drum kit, no picture';
  const preset = t.preset;
  if (!preset) return '';
  if (preset.source === 'name') return `Recognised as ${preset.label} from the track name`;
  if (preset.source === 'instrument') return `Recognised as ${preset.label} from the MIDI instrument`;
  return `Instrument unknown: ${preset.label.toLowerCase()}, judged by pitch`;
});

const volumeState = computed(() => {
  if (!s.value) return '';
  if (s.value.volumeEdited) return 'by hand';
  return track.value?.preset && state.settings?.volumePresets ? 'automatic' : 'unchanged';
});

const shapeState = computed(() => {
  if (!s.value || !track.value) return '';
  if (s.value.envelopeEdited) return 'by hand';
  const envelope = track.value.preset?.envelope;
  return envelope && state.settings?.envelopePresets ? `automatic · ${envelope}` : 'off';
});

function setVolume(value: number) {
  if (!s.value) return;
  s.value.volume = Math.round(value * 100) / 100;
  s.value.volumeEdited = true;
}

function setEnvelope(key: keyof Envelope, value: number) {
  if (!s.value) return;
  s.value[key] = value;
  s.value.envelopeEdited = true;
}

function envelopeOff() {
  if (s.value) Object.assign(s.value, ENVELOPE_OFF, { envelopeEdited: true });
}

function envelopeForAll() {
  if (!s.value || !song.value) return;
  const { attack, decay, sustain, release } = s.value;
  for (const other of song.value.tracks.filter(t => t.noteCount > 0)) {
    Object.assign(trackSettings(other.index), { attack, decay, sustain, release, envelopeEdited: true });
  }
}

const SLIDERS: { key: keyof Envelope; label: string; max: number; step: number; help: string }[] = [
  { key: 'attack', label: 'Attack', max: 1000, step: 5, help: 'How long the note takes to fade in' },
  { key: 'decay', label: 'Decay', max: 2000, step: 10, help: 'How long it then takes to fall to the sustain level' },
  { key: 'sustain', label: 'Sustain', max: 100, step: 1, help: 'Volume while the note is held' },
  { key: 'release', label: 'Release', max: 3000, step: 10, help: 'How long the note rings on after it ends' },
];

const formatEnvelope = (key: keyof Envelope, value: number) =>
  key === 'sustain' ? `${Math.round(value)} %` : formatMilliseconds(value);
</script>

<template>
  <div v-if="track && s" class="inspector" :class="{ columns }">
    <div class="col">
    <div class="d-flex align-start">
      <div class="flex-grow-1" style="min-width: 0">
        <div class="overline">Track {{ track.index + 1 }}<template v-if="columns"> · {{ track.family }}</template></div>
        <TrackName :track="track" :swatch="false" class="title" />
        <div v-if="columns" class="mono muted small mt-1">
          {{ track.noteCount.toLocaleString() }} {{ track.drumOnly ? 'hits' : 'notes' }} · {{ track.range }}
        </div>
        <div v-if="recognised" class="muted small mt-1">{{ recognised }}</div>
      </div>
      <v-btn :icon="mdiClose" variant="text" size="small" title="Close" @click="selectTrack(null)" />
    </div>

    <TrackRecording v-if="!track.drumOnly" :track="track" />

    <div class="field">
      <div class="label-row">
        <span>Volume</span>
        <span class="mono muted">
          {{ Number(s.volume).toFixed(2) }} · {{ volumeState }}
          <a v-if="s.volumeEdited && track.preset" href="#" title="Back to the automatic volume"
            @click.prevent="resetHandChanges(track.index, 'volume')">reset</a>
        </span>
      </div>
      <v-slider :model-value="s.volume" :min="0" :max="2" :step="0.05" @update:model-value="setVolume" />
    </div>

    <div class="pair">
      <label class="field">
        <span>Transpose</span>
        <v-text-field v-model.number="s.transpose" type="number" class="mono" title="Semitones, added to “Transpose all tracks”" />
      </label>
      <label class="field">
        <span>Exclude notes</span>
        <v-text-field v-model="s.exclude" placeholder="e.g. G3, F#" class="mono" :error-messages="excludeError"
          title="A name without octave removes it in every octave" />
      </label>
    </div>

    <v-checkbox v-if="columns && !track.drumOnly" v-model="s.hidePicture" label="Sound only (no picture)" />
    </div>

    <div class="col">
    <div v-if="!track.drumOnly" class="field">
      <div class="label-row">
        <span>Note shape</span>
        <span class="muted">
          {{ shapeState }}
          <a v-if="s.envelopeEdited && track.preset?.envelope" href="#" title="Back to the automatic note shape"
            @click.prevent="resetHandChanges(track.index, 'envelope')">reset</a>
        </span>
      </div>
      <EnvelopeGraph :envelope="s" :color="track.color" class="graph" @click="editShapeToggle = !editShapeToggle" />
      <div v-if="!editShape" class="shape-values mono">
        <span>attack {{ Math.round(s.attack) }}</span><span>decay {{ Math.round(s.decay) }}</span>
        <span>sustain {{ Math.round(s.sustain) }}%</span><span>release {{ Math.round(s.release) }}</span>
      </div>
      <div v-else class="sliders">
        <template v-for="slider in SLIDERS" :key="slider.key">
          <span class="muted" :title="slider.help">{{ slider.label }}</span>
          <v-slider :model-value="s[slider.key]" :min="0" :max="slider.max" :step="slider.step"
            @update:model-value="value => setEnvelope(slider.key, value)" />
          <span class="mono value">{{ formatEnvelope(slider.key, s[slider.key]) }}</span>
        </template>
      </div>
      <div class="d-flex flex-wrap ga-1">
        <v-btn v-if="!columns" size="small" variant="text" @click="editShapeToggle = !editShapeToggle">{{ editShape ? 'Done' : 'Edit shape' }}</v-btn>
        <v-btn size="small" variant="text" @click="envelopeOff">Turn off</v-btn>
        <v-btn size="small" variant="text" @click="envelopeForAll">Use for all tracks</v-btn>
      </div>
      <v-checkbox v-model="s.loopHeld" label="Loop notes held longer than the recording"
        title="Repeats a steady part at the end of the recorded note instead of falling silent. The picture keeps the last frame." />
    </div>

    <v-checkbox v-if="!columns && !track.drumOnly" v-model="s.hidePicture" label="Sound only (no picture)" />
    </div>
  </div>
  <div v-else class="empty muted">
    Click a track to change its volume, transposition, note shape and picture.
  </div>
</template>

<style scoped>
.inspector, .col { display: flex; flex-direction: column; gap: 18px; min-width: 0; }
.inspector.columns { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); gap: 0 24px; align-items: start; }
.inspector.columns .col { gap: 14px; }
.title { font-size: 17px; font-weight: 600; margin-top: 4px; max-width: 100%; }
.small { font-size: 12px; }
.field { display: flex; flex-direction: column; gap: 6px; min-width: 0; }
.label-row { display: flex; justify-content: space-between; gap: 8px; }
.label-row a { color: var(--m-accent); margin-left: 4px; }
.pair { display: flex; gap: 12px; }
.pair .field { flex: 1; }
.graph { cursor: pointer; height: 80px !important; }
.shape-values {
  display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 6px; font-size: 12px; text-align: center;
  color: #b9bbc1;
}
.sliders { display: grid; grid-template-columns: 60px 1fr 64px; gap: 0 10px; align-items: center; }
.value { text-align: right; font-size: 12px; }
.empty { padding: 8px 0; font-size: 13px; line-height: 1.5; }
</style>
