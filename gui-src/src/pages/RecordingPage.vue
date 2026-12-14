<script setup lang="ts">
// The instrument recordings, shared by all MIDI files: a list on the left, and the open one's video and the
// timestamps where each note starts. Tracks pick their recording on the Arrange page.
// A note start is placed on the waveform: the zoom shows the sound around the selected note, and its amber line is
// dragged onto the point where the sound begins.
import { computed, onBeforeUnmount, ref, shallowRef, watch } from 'vue';
import { mdiAlertCircleOutline, mdiCheck, mdiContentSave, mdiPlay, mdiPlus, mdiRefresh, mdiUpload, mdiWaveform } from '@mdi/js';
import WaveOverview from '../components/WaveOverview.vue';
import WaveZoom from '../components/WaveZoom.vue';
import { postJson, uploadWithProgress } from '../lib/api';
import { noteName } from '../lib/music';
import {
  type TimestampDoc, noteRows, parseTimestampDoc, parseTimestampValues, serializeTimestampDoc,
} from '../lib/timestamps';
import { MAX_SPAN, MIN_SPAN, type Waveform, findNoteStart, loadWaveform } from '../lib/waveform';
import {
  addRecording, confirmDialog, currentRecording, loadTimestamps, loadVideoList, makeDefaultRecording, recordingFacts,
  recordingSummary, removeRecording, saveTimestamps, song, state, trackRecording, usedTracks,
} from '../store';
import { FAMILY_ORDER } from '../lib/instruments';

/** The recording open in the editor. */
const rec = computed(() => currentRecording.value);
const ts = state.timestamps;

loadTimestamps();

// ---------- the library ----------

const INSTRUMENTS = [
  { title: 'none (chosen by hand only)', value: '' },
  ...FAMILY_ORDER.filter(family => family !== 'Percussion').map(family => ({ title: family, value: family })),
];

/** One line per recording: its file, whether it is ready, and the tracks of the open song that play from it. */
const library = computed(() => state.recordings.map((recording, index) => {
  const users = usedTracks.value.filter(t => !t.drumOnly && trackRecording(t).recording?.id === recording.id);
  return {
    recording,
    isDefault: index === 0,
    facts: recordingFacts(recording),
    usedBy: song.value ? (users.length ? `used by ${users.map(t => t.name).join(', ')}` : 'not used in this song') : '',
  };
}));

async function openRecording(id: string) {
  if (id === rec.value.id) return;
  if (ts.dirty && !await confirmDialog('Discard the unsaved timestamps of this recording?')) return;
  state.selectedRecording = id;
  uploadStatus.value = detectStatus.value = '';
  warnings.value = [];
  loadTimestamps(true);
}

function onAddRecording() {
  openRecording(addRecording().id);
}

async function onRemoveRecording() {
  const users = library.value.find(entry => entry.recording.id === rec.value.id)?.usedBy;
  if (!await confirmDialog(`Remove the recording "${rec.value.name}" from the list? Its video and timestamps file stay`
    + ` on disk.${users?.startsWith('used') ? ` Tracks that play from it (${users.slice(8)}) go back to automatic.` : ''}`)) return;
  ts.dirty = false;
  removeRecording(rec.value.id);
  loadTimestamps(true);
}

// ---------- video ----------

const player = ref<HTMLVideoElement>();
const recordingUrl = computed(() => {
  const path = (rec.value.videoPath || '').trim();
  return path ? `/api/recording?path=${encodeURIComponent(path)}` : '';
});
const currentTime = ref(0);
let playUntil: number | null = null;

function onTimeUpdate() {
  const video = player.value;
  if (!video) return;
  currentTime.value = video.currentTime;
  if (playUntil !== null && video.currentTime >= playUntil) {
    video.pause();
    playUntil = null;
  }
}

/** Shows the frame at this time, without playing. */
function showFrame(seconds: number) {
  const video = player.value;
  if (!video) return;
  if (!video.paused) video.pause();
  video.currentTime = Math.max(0, seconds);
  currentTime.value = video.currentTime;
}

function playRange(from: number, to: number | null) {
  const video = player.value;
  if (!video) return;
  video.currentTime = from;
  playUntil = to;
  video.play().catch(() => { });
}

// While playing, keep the playhead in the zoom moving smoothly (timeupdate only fires a few times a second).
let frameRequest = 0;
function followPlayback() {
  onTimeUpdate();
  if (player.value && !player.value.paused) frameRequest = requestAnimationFrame(followPlayback);
}
function onPlay() {
  cancelAnimationFrame(frameRequest);
  frameRequest = requestAnimationFrame(followPlayback);
}
function onPause() {
  playUntil = null;
  cancelAnimationFrame(frameRequest);
}
onBeforeUnmount(() => cancelAnimationFrame(frameRequest));

// ---------- the sound, for the waveform ----------

const wave = shallowRef<Waveform | null>(null);
const waveMessage = ref('');
let waveLoad = 0;

watch(() => (rec.value.videoPath || '').trim(), async path => {
  const id = ++waveLoad;
  wave.value = null;
  waveMessage.value = path ? 'Reading the sound of the recording…' : '';
  if (!path) return;
  try {
    const loaded = await loadWaveform(path);
    if (id !== waveLoad) return;
    wave.value = loaded;
    waveMessage.value = '';
    centerOnSelected();
  } catch (error) {
    if (id === waveLoad) waveMessage.value = (error as Error).message;
  }
}, { immediate: true });

// ---------- video upload ----------

const uploadStatus = ref('');
const uploading = ref(false);
const videoInput = ref<HTMLInputElement>();

async function uploadVideo() {
  const file = videoInput.value?.files?.[0];
  if (videoInput.value) videoInput.value.value = '';
  if (!file) return;
  uploading.value = true;
  try {
    const result = await uploadWithProgress<{ path: string; durationSeconds: number; hasAudio: boolean }>(
      `/api/upload-video?name=${encodeURIComponent(file.name)}`, file,
      fraction => { uploadStatus.value = `Uploading ${file.name}… ${Math.round(fraction * 100)} %`; });
    uploadStatus.value = `Uploaded to ${result.path} (${result.durationSeconds.toFixed(1)} s${result.hasAudio ? '' : ', no audio!'})`;
    // A recording that still has its made-up name is named after its first video.
    if (!rec.value.videoPath.trim() && /^Recording \d+$/.test(rec.value.name)) {
      rec.value.name = file.name.replace(/\.[^.]+$/, '');
    }
    rec.value.videoPath = result.path;
    // A new recording needs its own timestamps: suggest a file next to it, unless one is being edited.
    if (!ts.dirty) {
      rec.value.timestampsPath = result.path.replace(/\.[^./]+$/, '') + '_timestamps.txt';
      timestampsPathField.value = rec.value.timestampsPath;
      loadTimestamps(true);
    }
    loadVideoList();
  } catch (error) {
    uploadStatus.value = (error as Error).message;
  } finally {
    uploading.value = false;
  }
}

// ---------- timestamps file ----------

const timestampsPathField = ref(rec.value.timestampsPath);
watch(() => rec.value.timestampsPath, path => { timestampsPathField.value = path; });

async function applyTimestampsPath() {
  const path = timestampsPathField.value.trim();
  if (path === rec.value.timestampsPath) return;
  if (ts.dirty && !await confirmDialog('Discard the unsaved timestamps?')) {
    timestampsPathField.value = rec.value.timestampsPath;
    return;
  }
  rec.value.timestampsPath = path;
  ts.dirty = false;
  loadTimestamps(true);
}

async function reloadTimestamps() {
  if (ts.dirty && !await confirmDialog('Discard the unsaved changes and load the file again?')) return;
  ts.dirty = false;
  loadTimestamps(true);
}

// ---------- the notes ----------

const view = ref<'list' | 'text'>((localStorage.getItem('midi2vidi:timestampView') as 'list' | 'text') || 'list');
watch(view, value => localStorage.setItem('midi2vidi:timestampView', value));

const doc = computed(() => parseTimestampDoc(ts.text));
const rows = computed(() => noteRows(doc.value));
const values = computed(() => parseTimestampValues(ts.text));
const selected = ref(0);

const timeOf = (index: number) => {
  const entry = rows.value[index];
  if (!entry || entry.status === 'missing') return null;
  const value = Number(entry.row.time);
  return Number.isFinite(value) ? value : null;
};

const markers = computed(() => rows.value.map((entry, index) => ({ time: timeOf(index), status: entry.status })));
const selectedNote = computed(() => noteName(Math.round(rec.value.basePitch || 0) + selected.value));
/** The start of the selected note: the amber line. Null while it has no time yet. */
const line = computed(() => timeOf(selected.value));
const others = computed(() => markers.value.filter((_, index) => index !== selected.value)
  .map(marker => marker.time).filter((time): time is number => time !== null));

function setText(text: string) {
  ts.text = text;
  ts.dirty = true;
}

function editDoc(change: (doc: TimestampDoc) => void) {
  const copy = parseTimestampDoc(ts.text);
  change(copy);
  setText(serializeTimestampDoc(copy));
}

function setRowTime(rowIndex: number, time: string) {
  editDoc(copy => {
    const row = copy.rows[rowIndex];
    row.time = time.trim();
    row.kind = row.time ? 'note' : 'missing';
    // A time set by hand needs no more checking.
    row.comment = row.comment.replace(/\s*\(check:[^)]*\)/i, '').replace(/:\s*put its start time here$/i, '');
  });
}

/** Moves the selected note's start, rounded to whole milliseconds, and shows that frame of the video. */
function setLine(seconds: number) {
  const entry = rows.value[selected.value];
  if (!entry) return;
  const limit = wave.value?.duration ?? Infinity;
  const time = Math.round(Math.min(limit, Math.max(0, seconds)) * 1000) / 1000;
  setRowTime(entry.rowIndex, time.toFixed(3));
  showFrame(time);
  keepInView(time);
}

function select(index: number) {
  if (index < 0 || index >= rows.value.length) return;
  selected.value = index;
  centerOnSelected();
  const time = timeOf(index);
  if (time !== null) showFrame(time);
}

function addRow() {
  editDoc(copy => { copy.rows.push({ kind: 'missing', time: '', comment: 'added by hand' }); });
  select(rows.value.length - 1);
}

function removeRow(rowIndex: number) {
  editDoc(copy => { copy.rows.splice(rowIndex, 1); });
  selected.value = Math.min(selected.value, Math.max(0, rows.value.length - 1));
}

function playRow(index: number) {
  const from = timeOf(index);
  if (from === null) return;
  const next = markers.value.slice(index + 1).map(m => m.time).find(t => t !== null && t > from);
  playRange(from, next ?? null);
}

// A newly loaded timestamps file starts at its first note.
watch(() => ts.loadedPath, () => select(0));
watch(() => rows.value.length, count => { if (selected.value >= count) selected.value = Math.max(0, count - 1); });

// ---------- the zoom ----------

const viewStart = ref(0);
const viewSpan = ref(Number(localStorage.getItem('midi2vidi:zoomSpan')) || 0.6);
watch(viewSpan, span => localStorage.setItem('midi2vidi:zoomSpan', String(span)));

/** Where the selected note probably is when it has no time yet: after the note before, one usual gap later. */
function guessTime(index: number) {
  const known = markers.value.map(m => m.time).filter((t): t is number => t !== null);
  const gaps = known.slice(1).map((t, k) => t - known[k]).sort((a, b) => a - b);
  const gap = gaps.length ? gaps[Math.floor(gaps.length / 2)] : 1;
  for (let k = index - 1; k >= 0; k--) {
    const time = timeOf(k);
    if (time !== null) return time + gap * (index - k);
  }
  return 0;
}

function setView(start: number, span: number) {
  const duration = wave.value?.duration ?? Infinity;
  viewSpan.value = Math.min(MAX_SPAN, Math.max(MIN_SPAN, span));
  viewStart.value = Math.max(0, Math.min(start, duration - viewSpan.value));
}

function centerOnSelected() {
  const time = line.value ?? guessTime(selected.value);
  setView(time - viewSpan.value * 0.35, viewSpan.value);
}

function keepInView(time: number) {
  const margin = viewSpan.value * 0.05;
  if (time < viewStart.value + margin) setView(time - margin, viewSpan.value);
  else if (time > viewStart.value + viewSpan.value - margin) setView(time - viewSpan.value + margin, viewSpan.value);
}

// The span slider is logarithmic: the same slide doubles or halves the span anywhere on it.
const spanSlider = computed({
  get: () => Math.log(viewSpan.value / MIN_SPAN) / Math.log(MAX_SPAN / MIN_SPAN) * 100,
  set: value => {
    const center = line.value ?? viewStart.value + viewSpan.value / 2;
    const span = MIN_SPAN * Math.pow(MAX_SPAN / MIN_SPAN, value / 100);
    setView(center - (center - viewStart.value) * span / viewSpan.value, span);
  },
});
const spanText = computed(() => viewSpan.value < 1 ? `${Math.round(viewSpan.value * 1000)} ms` : `${viewSpan.value.toFixed(1)} s`);

/** Where the sound most suddenly gets louder near the line (or the middle of the zoom). */
const suggestion = computed(() => {
  if (!wave.value) return null;
  const around = line.value ?? guessTime(selected.value);
  const found = findNoteStart(wave.value, around, Math.min(0.25, Math.max(0.05, viewSpan.value / 3)));
  return found !== null && (line.value === null || Math.abs(found - line.value) >= 0.0005) ? found : null;
});

function onOverviewPick(time: number) {
  // Jump to the note whose start is nearest to the click.
  let best = -1, distance = Infinity;
  markers.value.forEach((marker, index) => {
    if (marker.time !== null && Math.abs(marker.time - time) < distance) { distance = Math.abs(marker.time - time); best = index; }
  });
  if (best >= 0 && wave.value && distance < wave.value.duration * 0.02) select(best);
  else setView(time - viewSpan.value / 2, viewSpan.value);
}

function onZoomKey(event: KeyboardEvent) {
  const step = event.shiftKey ? 0.01 : 0.001;
  if (event.key === 'ArrowLeft' || event.key === 'ArrowRight') {
    event.preventDefault();
    if (line.value !== null) setLine(line.value + (event.key === 'ArrowLeft' ? -step : step));
  } else if (event.key === 'ArrowUp' || event.key === 'ArrowDown') {
    event.preventDefault();
    select(selected.value + (event.key === 'ArrowUp' ? -1 : 1));
  } else if (event.key === ' ') {
    event.preventDefault();
    if (player.value && !player.value.paused) player.value.pause(); else playFromLine();
  } else if (event.key === 'Enter') {
    event.preventDefault();
    select(selected.value + 1);
  }
}

function playFromLine() {
  if (line.value !== null) playRow(selected.value);
}

// Text view: insert the line's time and play the note under the cursor.
const textArea = ref<HTMLTextAreaElement | null>(null);

function cursorLine(element: HTMLTextAreaElement) {
  const text = element.value, caret = element.selectionStart;
  const start = text.lastIndexOf('\n', caret - 1) + 1;
  const newline = text.indexOf('\n', caret);
  const end = newline === -1 ? text.length : newline;
  return { start, end, text: text.slice(start, end) };
}

function insertTimeInText() {
  const element = textArea.value;
  if (!element) return;
  const time = currentTime.value.toFixed(3);
  const current = cursorLine(element);
  if (current.text.trim() === '') element.setRangeText(time, current.start, current.end, 'end');
  else element.setRangeText('\n' + time, current.end, current.end, 'end');
  setText(element.value);
  element.focus();
}

function playTextLine() {
  const element = textArea.value;
  if (!element) return;
  const before = element.value.slice(0, cursorLine(element).end);
  const index = before.split('\n').map(text => text.split('#')[0]).join('\n').split(/[,;\s]+/).filter(Boolean).length - 1;
  const list = values.value.values;
  if (values.value.error || index < 0 || index >= list.length) return;
  playRange(list[index], list[index + 1] ?? null);
}

// ---------- detection ----------

const sensitivity = ref(0.5);
const detecting = ref(false);
const detectStatus = ref('');
const warnings = ref<string[]>([]);

async function detect() {
  const videoPath = (rec.value.videoPath || '').trim();
  if (!videoPath) { detectStatus.value = 'Choose or upload a video first.'; return; }
  if (ts.text.trim() && !await confirmDialog('Replace the timestamps with the detected ones?')) return;
  detecting.value = true;
  detectStatus.value = 'Listening to the recording…';
  warnings.value = [];
  try {
    const result = await postJson<{ text: string; basePitch: number | null; found: number; missing: number; warnings: string[] }>(
      '/api/detect-timestamps', { videoPath, sensitivity: sensitivity.value });
    setText(result.text);
    if (result.basePitch !== null) rec.value.basePitch = result.basePitch;
    detectStatus.value = `Found ${result.found} note(s)`
      + (result.basePitch !== null ? `, first note ${noteName(result.basePitch)}` : '')
      + (result.missing ? `, ${result.missing} missing` : '')
      + '. Check the notes marked “check”, then save.';
    warnings.value = result.warnings;
    select(0);
  } catch (error) {
    detectStatus.value = (error as Error).message;
  } finally {
    detecting.value = false;
  }
}

const HINT = 'Drag the line or click the wave · scroll to zoom, Shift+scroll to move · ← → move the line 1 ms, Shift 10 ms · ↑ ↓ other note · Space plays';

const statusIcon = { ok: mdiCheck, check: mdiAlertCircleOutline, missing: mdiAlertCircleOutline, error: mdiAlertCircleOutline };
const statusColor = { ok: 'var(--m-good)', check: 'var(--m-accent)', missing: 'var(--m-bad)', error: 'var(--m-bad)' };
</script>

<template>
  <div class="page">
    <aside class="library panel-border-right" aria-label="Recordings">
      <div class="library-head">
        <span class="overline">Recordings</span>
        <span class="spacer" />
        <v-btn size="small" :prepend-icon="mdiPlus" @click="onAddRecording">Add</v-btn>
      </div>
      <div class="library-list">
        <button v-for="entry in library" :key="entry.recording.id" type="button" class="library-item"
          :class="{ selected: entry.recording.id === rec.id }" @click="openRecording(entry.recording.id)">
          <span class="item-name">
            {{ entry.recording.name || '(no name)' }}
            <span v-if="entry.isDefault" class="faint">· default</span>
          </span>
          <span class="mono item-file">{{ entry.recording.videoPath || 'no video yet' }}</span>
          <span class="item-facts" :class="entry.facts.ok ? 'good' : 'accent'">{{ entry.facts.text }}</span>
          <span v-if="entry.usedBy" class="item-used faint">{{ entry.usedBy }}</span>
        </button>
      </div>
      <div class="library-detail panel-border-top">
        <v-text-field v-model="rec.name" label="Name" />
        <v-select v-model="rec.instrument" :items="INSTRUMENTS" label="Instrument"
          hint="Tracks of this instrument play from this recording when their recording is “auto”" persistent-hint />
        <div class="d-flex ga-2">
          <v-btn size="small" variant="text" :disabled="state.recordings[0]?.id === rec.id"
            title="Play every track whose instrument no recording matches" @click="makeDefaultRecording(rec.id)">
            Make default
          </v-btn>
          <v-spacer />
          <v-btn size="small" variant="text" :disabled="state.recordings.length <= 1" @click="onRemoveRecording">Remove</v-btn>
        </div>
      </div>
    </aside>

    <section class="left">
      <div class="top">
        <v-combobox v-model="rec.videoPath" :items="state.videos" label="Instrument video" class="video-select" />
        <v-btn height="40" :prepend-icon="mdiUpload" :loading="uploading" title="Upload a video of your instrument"
          @click="videoInput?.click()">Upload</v-btn>
        <input ref="videoInput" type="file" accept="video/*" hidden @change="uploadVideo">
        <span class="spacer" />
        <v-select v-model="sensitivity" label="Sensitivity" class="sensitivity" :items="[
          { title: 'low (noisy recording)', value: 0.25 }, { title: 'normal', value: 0.5 },
          { title: 'high (quiet notes)', value: 0.75 }]" />
        <v-btn color="primary" variant="flat" height="40" :prepend-icon="mdiWaveform" :loading="detecting" @click="detect"
          title="Listen to the recording and find where each note starts">Detect</v-btn>
      </div>
      <div v-if="uploadStatus || detectStatus || warnings.length" class="small muted status-line">
        <span>{{ uploadStatus || detectStatus }}</span>
        <v-tooltip v-if="warnings.length" :text="warnings.join('\n')" max-width="520">
          <template #activator="{ props: tip }">
            <span v-bind="tip" class="accent remarks">{{ warnings.length }} remark(s)</span>
          </template>
        </v-tooltip>
      </div>

      <div class="editing">
        <div class="screen">
          <video v-if="recordingUrl" ref="player" :key="recordingUrl" :src="recordingUrl" preload="auto"
            @timeupdate="onTimeUpdate" @seeked="onTimeUpdate" @loadedmetadata="onTimeUpdate" @play="onPlay" @pause="onPause" />
          <div v-else class="faint pa-4">Choose or upload a video of the instrument playing one note after another.</div>
          <span v-if="recordingUrl" class="caption mono">frame at {{ currentTime.toFixed(3) }} s</span>
        </div>
        <div class="editing-info">
          <span class="overline">Editing · {{ rec.name }}</span>
          <span v-if="rows.length" class="editing-title">
            {{ selectedNote }}
            <span class="mono accent">{{ line === null ? 'no time yet' : `${line.toFixed(3)} s` }}</span>
          </span>
          <span v-else class="editing-title muted">No notes yet</span>
          <span class="muted lede">
            <template v-if="!rows.length">Detect the timestamps, or add notes on the right.</template>
            <template v-else-if="line === null">Click the wave where this note starts.</template>
            <template v-else>The video shows the frame under the amber line. Drag the line onto the start of the sound; the green wave is what you hear.</template>
          </span>
          <span :class="recordingSummary.ok ? 'good' : 'accent'" class="small">{{ recordingSummary.text }}</span>
        </div>
      </div>

      <div class="panel">
        <div class="panel-head">
          <span class="panel-title">Whole recording</span><span>click a note to jump to it</span>
        </div>
        <div class="overview-box">
          <WaveOverview :wave="wave" :markers="markers" :selected="selected" :view-start="viewStart" :view-span="viewSpan"
            @pick="onOverviewPick" />
        </div>
      </div>

      <div class="panel zoom-panel">
        <div class="panel-head">
          <span class="panel-title">Zoom</span>
          <span class="mono">{{ viewStart.toFixed(2) }} – {{ (viewStart + viewSpan).toFixed(2) }} s</span>
          <span class="spacer" />
          <label class="span-control">Span
            <input v-model.number="spanSlider" type="range" min="0" max="100" step="0.5">
            <span class="mono">{{ spanText }}</span>
          </label>
        </div>
        <div class="zoom-box">
          <WaveZoom v-if="wave" :wave="wave" :start="viewStart" :span="viewSpan" :line="line" :suggestion="suggestion"
            :playhead="currentTime" :others="others" @line="setLine" @view="setView" @keydown="onZoomKey" />
          <div v-else class="faint wave-message">{{ waveMessage || 'Choose a video with sound.' }}</div>
        </div>
      </div>

      <div class="actions">
        <v-btn color="primary" variant="flat" :prepend-icon="mdiPlay" :disabled="line === null" @click="playFromLine">
          Play from line
        </v-btn>
        <v-btn :disabled="suggestion === null" @click="suggestion !== null && setLine(suggestion)">
          Use detected{{ suggestion !== null ? ` ${suggestion.toFixed(3)}` : '' }}
        </v-btn>
        <span class="spacer" />
        <span class="faint hint" :title="HINT">{{ HINT }}</span>
      </div>
    </section>

    <aside class="editor panel-border-left">
      <div class="d-flex ga-2 align-center">
        <v-text-field v-model="timestampsPathField" label="Timestamps file" hint="A .txt file in the project folder; a new name creates it"
          @update:focused="(focused: boolean) => !focused && applyTimestampsPath()"
          @keydown.enter="($event.target as HTMLInputElement).blur()" />
        <v-text-field v-model.number="rec.basePitch" type="number" label="First recorded note" style="max-width: 150px"
          :suffix="noteName(Math.round(rec.basePitch || 0))" />
      </div>

      <div class="d-flex align-center ga-2 mt-3">
        <span class="section-title">Note starts</span>
        <v-spacer />
        <template v-if="view === 'text'">
          <v-btn size="small" :disabled="!recordingUrl" title="Insert the video's current time as a new line below the cursor"
            @click="insertTimeInText">Insert current time</v-btn>
          <v-btn size="small" :disabled="!recordingUrl" title="Play the note under the cursor, up to the next one"
            @click="playTextLine">Play note at cursor</v-btn>
        </template>
        <v-btn-toggle v-model="view" mandatory density="compact">
          <v-btn value="list">List</v-btn>
          <v-btn value="text">Text</v-btn>
        </v-btn-toggle>
      </div>

      <div v-if="view === 'list'" class="rows mt-2">
        <div v-for="(entry, index) in rows" :key="entry.rowIndex" class="row" :class="{ selected: index === selected }"
          @click="select(index)">
          <span class="mono note">{{ noteName(Math.round(rec.basePitch || 0) + index) }}</span>
          <input class="mono time-input" :value="entry.row.time" placeholder="missing" spellcheck="false"
            @focus="select(index)" @change="setRowTime(entry.rowIndex, ($event.target as HTMLInputElement).value)">
          <v-icon :icon="statusIcon[entry.status]" size="16" :style="{ color: statusColor[entry.status] }" :title="entry.message || 'OK'" />
          <span class="comment text-truncate" :class="entry.status === 'ok' ? 'faint' : 'muted'" :title="entry.message || entry.row.comment">
            {{ entry.message || entry.row.comment }}
          </span>
          <v-btn size="x-small" variant="text" :icon="mdiPlay" :disabled="!recordingUrl || timeOf(index) === null"
            title="Play this note up to the next one" @click.stop="playRow(index)" />
          <v-btn size="x-small" variant="text" title="Remove this note" @click.stop="removeRow(entry.rowIndex)">×</v-btn>
        </div>
        <div v-if="!rows.length" class="faint pa-4 small">No timestamps yet: detect them, or add one note at a time.</div>
        <v-btn class="mt-2" size="small" variant="text" @click="addRow">Add note</v-btn>
      </div>
      <textarea v-else ref="textArea" :value="ts.text" class="mono mt-2 text-area" spellcheck="false"
        @input="setText(($event.target as HTMLTextAreaElement).value)" />

      <div class="d-flex align-center ga-2 mt-3">
        <v-btn color="primary" variant="flat" :prepend-icon="mdiContentSave" :disabled="!ts.dirty || !!values.error"
          @click="saveTimestamps">Save timestamps</v-btn>
        <v-btn :prepend-icon="mdiRefresh" variant="text" @click="reloadTimestamps">Reload</v-btn>
        <v-spacer />
        <span class="small" :class="values.error ? 'bad' : 'muted'">
          {{ values.error || (ts.dirty ? 'Not saved' : ts.message) }}
        </span>
      </div>
    </aside>
  </div>
</template>

<style scoped>
.page {
  display: grid; grid-template-columns: clamp(240px, 16vw, 320px) minmax(0, 1fr) clamp(380px, 24vw, 560px);
  grid-template-rows: minmax(0, 1fr); min-height: 0; overflow: hidden;
}
.small { font-size: 12px; }

/* Library: the list scrolls; the open recording's name and instrument stay below it. */
.library { background: var(--m-panel); display: flex; flex-direction: column; min-height: 0; overflow: hidden; }
.library-head { display: flex; align-items: center; gap: 8px; padding: 12px 12px 8px 16px; }
.library-list { flex: 1 1 0; min-height: 60px; overflow-y: auto; }
.library-item {
  display: flex; flex-direction: column; gap: 2px; width: 100%; padding: 8px 16px; text-align: left;
  color: var(--m-text); border-bottom: 1px solid var(--m-line); cursor: pointer;
}
.library-item:hover { background: rgba(255, 255, 255, 0.03); }
.library-item.selected { background: var(--m-field); box-shadow: inset 2px 0 0 var(--m-accent); }
.item-name { font-weight: 500; }
.item-file { font-size: 11px; color: var(--m-muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
.item-facts, .item-used { font-size: 11px; }
.library-detail { flex: none; display: flex; flex-direction: column; gap: 10px; padding: 12px 16px; }
.spacer { flex: 1; }

/* Left: everything fits the window; the zoom takes the height that is left. */
.left { padding: 14px 20px; display: flex; flex-direction: column; gap: 10px; min-height: 0; overflow: hidden; }
.left > * { flex: none; }
.left > .zoom-panel { flex: 1 1 0; min-height: 0; }
.top { display: flex; align-items: center; gap: 8px; min-width: 0; }
.top > * { flex: none; }
.top > .video-select { flex: 1 1 260px; min-width: 120px; max-width: 420px; }
.top > .spacer { flex: 1 1 0; min-width: 0; }
.top > .sensitivity { flex: 0 1 190px; min-width: 120px; }
.status-line { display: flex; gap: 12px; margin-top: -4px; }
.remarks { cursor: help; text-decoration: underline dotted; }

.editing { display: flex; gap: 14px; align-items: stretch; }
.screen {
  position: relative; flex: 0 0 clamp(200px, 22vw, 480px); aspect-ratio: 16 / 9; max-height: 22vh;
  background: #000; border: 1px solid var(--m-line); border-radius: 4px; overflow: hidden;
  display: flex; align-items: center; justify-content: center; font-size: 13px;
}
.screen video { width: 100%; height: 100%; object-fit: contain; display: block; }
.caption {
  position: absolute; left: 8px; bottom: 8px; background: rgba(0, 0, 0, 0.7); padding: 2px 7px; border-radius: 3px;
  font-size: 11px;
}
.editing-info { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 6px; justify-content: center; }
.editing-title { font-size: 22px; font-weight: 600; }
.lede { line-height: 1.4; max-width: 560px; overflow: hidden; display: -webkit-box; -webkit-line-clamp: 3; -webkit-box-orient: vertical; }

.panel { border: 1px solid var(--m-line); border-radius: 4px; background: var(--m-panel); display: flex; flex-direction: column; min-height: 0; }
.panel-head {
  display: flex; flex-wrap: wrap; align-items: center; gap: 12px; padding: 8px 12px; border-bottom: 1px solid var(--m-line);
  color: var(--m-muted); font-size: 12px;
}
.panel-title { color: var(--m-text); font-weight: 500; }
.overview-box { padding: 8px 12px; }
.zoom-box { flex: 1; min-height: 60px; padding: 8px 12px 4px; position: relative; display: flex; flex-direction: column; }
.zoom-box > * { flex: 1 1 0; min-height: 0; }
.wave-message { position: absolute; inset: 0; display: flex; align-items: center; justify-content: center; }
.span-control { display: flex; align-items: center; gap: 8px; }
.span-control input { width: 140px; accent-color: var(--m-accent); }
.actions { display: flex; align-items: center; gap: 8px; min-width: 0; }
.actions .hint { min-width: 0; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }

/* Right: the note list scrolls inside itself. */
.editor { background: var(--m-panel); padding: 16px; overflow: hidden; display: flex; flex-direction: column; min-height: 0; }
.editor > * { flex: none; }
.editor > .rows, .editor > .text-area { flex: 1 1 0; min-height: 80px; overflow-x: hidden; overflow-y: auto; }
.text-area {
  width: 100%; resize: none; background: var(--m-field); color: var(--m-text); border: 1px solid var(--m-line-strong);
  border-radius: 3px; padding: 8px 10px; font-size: 13px; line-height: 1.5; outline: none;
}
.text-area:focus { border-color: var(--m-accent); }
.rows { border-top: 1px solid var(--m-line); }
.row {
  display: grid; grid-template-columns: 44px 84px 20px minmax(0, 1fr) 28px 28px; align-items: center; gap: 6px;
  min-height: 32px; padding: 0 4px; border-bottom: 1px solid var(--m-line); font-size: 13px; cursor: pointer;
}
.row.selected { background: var(--m-field); box-shadow: inset 2px 0 0 var(--m-accent); }
.note { color: var(--m-muted); }
.time-input {
  width: 100%; background: transparent; border: 1px solid transparent; border-radius: 3px; padding: 3px 6px;
  color: var(--m-text); font-size: 13px; outline: none;
}
.row:hover .time-input, .time-input:focus { border-color: var(--m-line-strong); background: var(--m-field); }
.time-input:focus { border-color: var(--m-accent); }
.comment { font-size: 12px; min-width: 0; }
/* Compact buttons in the rows, so a row is never wider than the list. */
.row :deep(.v-btn) { min-width: 0; width: 28px; height: 28px; padding: 0; }
</style>
