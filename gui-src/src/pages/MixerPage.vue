<script setup lang="ts">
// All tracks side by side as channel strips, for songs with many tracks; the selected strip's settings on the right.
import { computed, ref } from 'vue';
import { mdiEyeOffOutline, mdiEyeOutline } from '@mdi/js';
import PreviewStrip from '../components/PreviewStrip.vue';
import SourceIcon from '../components/SourceIcon.vue';
import TrackInspector from '../components/TrackInspector.vue';
import { FAMILY_ORDER, type Family } from '../lib/instruments';
import {
  type Track, confirmDialog, resetHandChanges, selectTrack, state, trackSettings, usableTracks,
} from '../store';

const filter = ref<'all' | 'used' | 'changed'>('all');
const grouped = ref(localStorage.getItem('midi2vidi:mixerGrouped') !== 'false');
const search = ref('');

const isChanged = (track: Track) => {
  const s = trackSettings(track.index);
  return !!(s.volumeEdited || s.envelopeEdited);
};

const counts = computed(() => ({
  all: usableTracks.value.length,
  used: usableTracks.value.filter(t => trackSettings(t.index).use).length,
  changed: usableTracks.value.filter(isChanged).length,
}));

const visible = computed(() => {
  const term = search.value.trim().toLowerCase();
  return usableTracks.value.filter(track => {
    if (filter.value === 'used' && !trackSettings(track.index).use) return false;
    if (filter.value === 'changed' && !isChanged(track)) return false;
    return !term || track.name.toLowerCase().includes(term) || (track.preset?.label || '').toLowerCase().includes(term);
  });
});

const groups = computed(() => {
  if (!grouped.value) return [{ family: null as Family | null, tracks: visible.value }];
  return FAMILY_ORDER
    .map(family => ({ family: family as Family | null, tracks: visible.value.filter(t => t.family === family) }))
    .filter(group => group.tracks.length);
});

function setGrouped(event: Event) {
  grouped.value = (event.target as HTMLInputElement).checked;
  localStorage.setItem('midi2vidi:mixerGrouped', String(grouped.value));
}

function setVolume(track: Track, value: number) {
  const s = trackSettings(track.index);
  s.volume = Math.round(Math.min(2, Math.max(0, value || 0)) * 100) / 100;
  s.volumeEdited = true;
}

async function resetAll() {
  if (await confirmDialog(`Undo the hand changes of ${counts.value.changed} track(s)? Their volume and note shape go back to the automatic settings.`)) {
    resetHandChanges(null);
  }
}

const HINT = 'Scroll sideways for more tracks · the icon under each fader shows how the instrument was identified '
  + '(tag = by its name, keys = by its MIDI instrument, steps = by pitch, drum = drum channel); hover it for details · '
  + 'amber value = set by hand · double-click a fader to go back to automatic';
</script>

<template>
  <div class="mixer">
    <PreviewStrip />

    <div class="toolbar">
      <input v-model="search" type="search" placeholder="Find track…" aria-label="Find track" class="search">
      <div role="group" aria-label="Show" class="segmented">
        <button :class="{ on: filter === 'all' }" @click="filter = 'all'">All {{ counts.all }}</button>
        <button :class="{ on: filter === 'used' }" @click="filter = 'used'">Used {{ counts.used }}</button>
        <button :class="{ on: filter === 'changed' }" @click="filter = 'changed'">Changed by hand {{ counts.changed }}</button>
      </div>
      <label class="check"><input type="checkbox" :checked="grouped" @change="setGrouped"> Group by instrument family</label>
      <span class="spacer" />
      <template v-if="state.settings">
        <label class="check"><input v-model="state.settings.volumePresets" type="checkbox"> Automatic volume regulation</label>
        <label class="check"><input v-model="state.settings.envelopePresets" type="checkbox"> Automatic note shaping</label>
      </template>
      <button class="plain" :disabled="!counts.changed" @click="resetAll">Reset hand changes</button>
    </div>

    <div class="body">
      <section class="strips-area" aria-label="Mixer">
        <div class="groups">
          <div v-if="!visible.length" class="muted pa-4">No track matches.</div>
          <div v-for="group in groups" :key="group.family ?? 'all'" class="group">
            <div v-if="group.family" class="group-title">
              <span>{{ group.family }}</span>
              <span class="mono count">{{ group.tracks.filter(t => trackSettings(t.index).use).length }} of {{ group.tracks.length }}</span>
            </div>
            <div class="strips">
              <div v-for="t in group.tracks" :key="t.index" class="strip"
                :class="{ off: !trackSettings(t.index).use, selected: state.settings?.selectedTrack === t.index }"
                @click="selectTrack(t.index)">
                <span class="color" :style="{ background: t.color }" />
                <input v-model="trackSettings(t.index).use" type="checkbox" class="use" aria-label="Use track"
                  :title="trackSettings(t.index).use ? 'Used: untick to leave it out' : 'Not used: tick to use it'">
                <span class="mono num">{{ t.index + 1 }}</span>
                <span class="name" :title="t.name">{{ t.name }}</span>
                <div class="fader-box">
                  <input class="fader" type="range" min="0" max="2" step="0.05" :value="trackSettings(t.index).volume"
                    :style="{ accentColor: t.color }" aria-label="Volume" title="Double-click to go back to the automatic volume"
                    @input="setVolume(t, Number(($event.target as HTMLInputElement).value))"
                    @dblclick="resetHandChanges(t.index, 'volume')">
                </div>
                <span class="mono value" :class="{ accent: trackSettings(t.index).volumeEdited }"
                  :title="trackSettings(t.index).volumeEdited ? 'Set by hand' : 'Automatic'">
                  {{ Number(trackSettings(t.index).volume).toFixed(2) }}
                </span>
                <SourceIcon :track="t" />
                <button class="picture" :disabled="t.drumOnly"
                  :title="t.drumOnly ? 'Drums have no picture' : trackSettings(t.index).hidePicture ? 'Sound only: click to show its picture' : 'Shown in the video: click for sound only'"
                  @click.stop="trackSettings(t.index).hidePicture = !trackSettings(t.index).hidePicture">
                  <v-icon :icon="trackSettings(t.index).hidePicture || t.drumOnly ? mdiEyeOffOutline : mdiEyeOutline" size="14" />
                </button>
              </div>
            </div>
          </div>
        </div>
        <p class="hint" :title="HINT">{{ HINT }}</p>
      </section>

      <aside class="settings" aria-label="Track settings">
        <TrackInspector columns />
      </aside>
    </div>
  </div>
</template>

<style scoped>
.mixer { display: flex; flex-direction: column; min-height: 0; overflow: hidden; }
.mixer > * { flex: none; }
.small { font-size: 12px; }
.spacer { flex: 1; }

.toolbar { display: flex; flex-wrap: wrap; align-items: center; gap: 12px; padding: 10px 16px; }
.search {
  background: var(--m-field); color: var(--m-text); border: 1px solid var(--m-line-strong); border-radius: 4px;
  padding: 7px 10px; width: 200px; outline: none; font: inherit;
}
.search:focus { border-color: var(--m-accent); }
.segmented { display: flex; border: 1px solid var(--m-line-strong); border-radius: 4px; overflow: hidden; }
.segmented button { background: none; color: var(--m-muted); border: 0; padding: 7px 12px; cursor: pointer; font: inherit; }
.segmented button + button { border-left: 1px solid var(--m-line-strong); }
.segmented button.on { background: var(--m-line); color: var(--m-text); }
.check { display: flex; align-items: center; gap: 8px; color: #b9bbc1; cursor: pointer; }
.check input { accent-color: var(--m-accent); width: 16px; height: 16px; margin: 0; }
.plain {
  background: none; color: var(--m-text); border: 1px solid var(--m-line-strong); border-radius: 4px;
  padding: 7px 12px; cursor: pointer; font: inherit;
}
.plain:disabled { color: var(--m-faint); cursor: default; }

.mixer > .body { flex: 1 1 0; min-height: 0; display: flex; border-top: 1px solid var(--m-line); }
/* The strips take the height that is left; many tracks scroll sideways, never down. */
.strips-area {
  flex: 1 1 0; min-width: 0; min-height: 0; display: flex; flex-direction: column; padding: 12px 16px;
  overflow-x: auto; overflow-y: hidden;
}
.groups { flex: 1 1 0; min-height: 0; display: flex; gap: 14px; width: max-content; }
.group { display: flex; flex-direction: column; gap: 6px; min-height: 0; }
.group-title {
  display: flex; justify-content: space-between; align-items: baseline; gap: 8px; padding: 0 2px 4px;
  border-bottom: 1px solid var(--m-line-strong); color: var(--m-muted); font-size: 11px; text-transform: uppercase;
  letter-spacing: 0.08em;
}
.group-title .count { text-transform: none; letter-spacing: 0; }
.strips { flex: 1 1 0; min-height: 0; display: flex; gap: 4px; }
.strip {
  width: 62px; box-sizing: border-box; display: flex; flex-direction: column; align-items: center; gap: 6px;
  padding: 8px 4px; border-radius: 4px; background: #18191c; cursor: pointer; user-select: none; min-height: 0;
}
.strip.selected { background: #24262b; outline: 1px solid var(--m-accent); }
.strip.off { opacity: 0.45; }
.strip > * { flex: none; }
.color { width: 100%; height: 3px; border-radius: 2px; }
.use { accent-color: var(--m-accent); width: 16px; height: 16px; margin: 0; cursor: pointer; }
.num { font-size: 10px; color: var(--m-faint); }
.name { width: 100%; height: 28px; overflow: hidden; font-size: 11px; font-weight: 500; text-align: center; line-height: 1.25; word-break: break-word; }
.strip > .fader-box { flex: 1 1 0; min-height: 60px; display: flex; justify-content: center; }
.fader { writing-mode: vertical-lr; direction: rtl; width: 26px; height: 100%; margin: 0; cursor: pointer; }
.value { font-size: 12px; }
.picture {
  width: 36px; height: 30px; display: grid; place-items: center; border-radius: 4px;
  border: 1px solid var(--m-line-strong); background: var(--m-field); color: var(--m-text); cursor: pointer;
}
.picture:disabled { background: none; color: #5a5c63; cursor: default; }
.hint {
  flex: none; margin: 10px 0 0; color: var(--m-faint); font-size: 12px; white-space: nowrap; overflow: hidden;
  text-overflow: ellipsis; position: sticky; left: 0; max-width: 100%;
}

/* Wide enough for the track settings in two columns, so they fit without scrolling. */
.settings {
  flex: 0 0 clamp(540px, 38vw, 760px); border-left: 1px solid var(--m-line); padding: 14px 16px;
  overflow-y: auto; box-sizing: border-box;
}
</style>
