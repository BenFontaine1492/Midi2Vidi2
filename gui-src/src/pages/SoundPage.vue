<script setup lang="ts">
// Settings for the sound of the whole song.
import { computed } from 'vue';
import { mdiRestore } from '@mdi/js';
import PreviewPanel from '../components/PreviewPanel.vue';
import SettingRow from '../components/SettingRow.vue';
import { formatShortTime } from '../lib/music';
import { confirmDialog, resetSongSettings, settings, song, songLength } from '../store';

/** Computed: resetting replaces the settings object. */
const s = computed(() => settings());

const tempoText = computed(() => {
  const bpm = song.value!.initialBpm;
  const round = (value: number) => Math.round(value * 100) / 100;
  if (!s.value.bpmOffset) return `${round(bpm)} BPM · ${formatShortTime(songLength.value)} long`;
  const result = bpm + s.value.bpmOffset;
  return result > 0
    ? `${round(bpm)} → ${round(result)} BPM · ${formatShortTime(songLength.value)} long`
    : 'The tempo would be 0 or less.';
});

async function reset() {
  if (await confirmDialog('Reset all settings of this song (tracks, sound and video) to the defaults? The instrument recording is kept.')) {
    await resetSongSettings();
  }
}
</script>

<template>
  <div class="page">
    <section class="form">
      <div class="section-title mb-1">Sound</div>
      <SettingRow label="Transpose all tracks" help="12 = one octave up. Each track can add its own transposition on the Arrange page.">
        <v-text-field v-model.number="s.transpose" type="number" suffix="semitones" style="max-width: 200px" />
      </SettingRow>
      <SettingRow label="Tempo change" :help="tempoText">
        <v-text-field v-model.number="s.bpmOffset" type="number" suffix="BPM" style="max-width: 200px"
          :error="song!.initialBpm + s.bpmOffset <= 0" />
      </SettingRow>
      <SettingRow label="Automatic volume regulation"
        help="Balances the tracks so low instruments do not drown out the rest: each track gets a volume that suits its instrument, e.g. Tuba 0.5, Cello 0.6, Trombone 0.7, Flute and Violin 1. The instrument is recognised from the track name, else from the MIDI instrument; if neither tells, lower tracks get quieter. Volumes you set yourself are kept; drum tracks are not changed.">
        <v-switch v-model="s.volumePresets" :label="s.volumePresets ? 'On' : 'Off'" />
      </SettingRow>
      <SettingRow label="Automatic note shaping"
        help="Shapes how each note starts and ends to suit its instrument: strings, winds and voices fade in and out softly, harp, piano and mallets ring out, timpani ring long. Tracks whose instrument is not known, drum tracks and envelopes you set yourself are not changed.">
        <v-switch v-model="s.envelopePresets" :label="s.envelopePresets ? 'On' : 'Off'" />
      </SettingRow>
      <SettingRow label="Play chords" help="Hear every note that is played together; the picture shows the highest note. If this is turned off and a track has chords, only the highest note is played.">
        <v-switch v-model="s.chords" :label="s.chords ? 'On' : 'Off'" />
      </SettingRow>
      <SettingRow label="Balance chord volume" help="Notes played together get quieter, so chords are about as loud as single notes. Only with “Play chords”.">
        <v-switch v-model="s.balanceChords" :disabled="!s.chords" :label="s.balanceChords && s.chords ? 'On' : 'Off'" />
      </SettingRow>
      <SettingRow label="Include drums" help="Play the notes on MIDI channel 10 with the built-in drum kit (assets/drums). Drums are mixed into the sound and have no picture of their own; the track volume sets how loud they are.">
        <v-switch v-model="s.includeDrums" :label="s.includeDrums ? 'On' : 'Off'" />
      </SettingRow>
      <SettingRow label="Sample offset" help="Start each recorded note later, e.g. to skip the pick attack.">
        <v-text-field v-model.number="s.sampleOffset" type="number" step="0.01" suffix="s" style="max-width: 200px" />
      </SettingRow>
      <div class="mt-6">
        <v-btn :prepend-icon="mdiRestore" variant="text" @click="reset">Reset this song's settings</v-btn>
      </div>
    </section>
    <aside class="side panel-border-left">
      <PreviewPanel class="pa-4" />
    </aside>
  </div>
</template>

<style scoped>
.page { display: grid; grid-template-columns: minmax(0, 1fr) clamp(400px, 30vw, 760px); grid-template-rows: minmax(0, 1fr); min-height: 0; }
.page { overflow: hidden; }
/* Two columns of settings on wide screens, one on narrow ones; anything more scrolls down, never sideways. */
.form {
  padding: 20px 28px; overflow-x: hidden; overflow-y: auto; display: grid; align-content: start;
  grid-template-columns: repeat(auto-fill, minmax(min(100%, 520px), 1fr)); column-gap: 48px;
}
.form > .section-title, .form > :last-child:not(.setting) { grid-column: 1 / -1; }
.side { background: var(--m-panel); overflow: auto; }
</style>
