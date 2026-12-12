<script lang="ts">
// Step times survive switching pages: kept per render (status version) outside the component.
const stepTimes = new Map<string, { start?: number; end?: number }>();
</script>

<script setup lang="ts">
// Rendering the full video: what is rendered, the progress of every step, the log, and the finished videos.
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue';
import { mdiPlay } from '@mdi/js';
import { api, megabytes } from '../lib/api';
import {
  cancelRender, estimateSecondsLeft, failureText, openOutputFolder, shownTracks, song, startRender, state, usedTracks,
} from '../store';

interface OutputFile { name: string; bytes: number; modified: string }
interface VideoInfo { duration: number; width: number; height: number }

const files = ref<OutputFile[]>([]);
const playing = ref<string | null>(null);
const player = ref<HTMLVideoElement>();
const infos = reactive<Record<string, VideoInfo>>({});

async function loadFiles() {
  try {
    files.value = (await api<{ files: OutputFile[] }>('/api/outputs')).files;
    files.value.slice(0, 40).forEach(readInfo);
  } catch { /* the list is only a convenience */ }
}
onMounted(loadFiles);

/** Reads length and size of a finished video, then lets go of the file so a new render can replace it. */
function readInfo(file: OutputFile) {
  const key = `${file.name}|${file.modified}`;
  if (infos[key]) return;
  const video = document.createElement('video');
  video.preload = 'metadata';
  video.muted = true;
  const release = () => { video.removeAttribute('src'); video.load(); };
  video.onloadedmetadata = () => {
    infos[key] = { duration: video.duration, width: video.videoWidth, height: video.videoHeight };
    release();
  };
  video.onerror = release;
  video.src = `/api/output-file?name=${encodeURIComponent(file.name)}`;
}
const infoOf = (file: OutputFile) => infos[`${file.name}|${file.modified}`];

const status = computed(() => state.status);
const running = computed(() => status.value?.state === 'running');
const fraction = computed(() => status.value?.progress?.fraction ?? 0);
const steps = computed(() => status.value?.progress?.steps ?? []);

watch(() => [status.value?.state, status.value?.version], () => { if (status.value?.state === 'done') loadFiles(); });

// A new render may replace a shown file: let go of it first.
watch(() => state.releaseCounter, () => {
  player.value?.pause();
  playing.value = null;
});

const tick = ref(0);
let timer: number | undefined;
onMounted(() => { timer = window.setInterval(() => tick.value++, 1000); });
onBeforeUnmount(() => clearInterval(timer));

// Notes when each step starts and ends, to show how long it took.
watch(steps, list => {
  const now = Date.now();
  for (const step of list) {
    const key = `${status.value?.version}|${step.label}`;
    const times = stepTimes.get(key) ?? {};
    if (step.fraction > 0 && times.start === undefined) times.start = now;
    if (step.fraction >= 1 && times.end === undefined) times.end = now;
    stepTimes.set(key, times);
  }
}, { immediate: true });

const duration = (seconds: number) =>
  seconds < 10 ? `${seconds.toFixed(1)} s` : seconds < 90 ? `${Math.round(seconds)} s` : `${Math.round(seconds / 60)} min`;

type StepState = 'done' | 'running' | 'waiting';
const rows = computed(() => steps.value.map(step => {
  const times = stepTimes.get(`${status.value?.version}|${step.label}`);
  const stepState: StepState = step.fraction >= 1 ? 'done'
    : running.value && (step.fraction > 0 || step.label === status.value?.progress?.stage) ? 'running' : 'waiting';
  let value = 'waiting';
  if (stepState === 'done') value = times?.start !== undefined && times.end !== undefined ? duration((times.end - times.start) / 1000) : 'done';
  else if (stepState === 'running') value = `${Math.round(step.fraction * 100)} %`;
  else if (!running.value) value = '—';
  return { label: step.label, fraction: step.fraction, state: stepState, value };
}));

const timeLeft = computed(() => {
  void tick.value;
  const left = estimateSecondsLeft();
  if (left === null) return running.value ? (status.value?.progress?.stage || 'starting') : '';
  return left < 60 ? `about ${Math.max(1, Math.round(left))} s left` : `about ${Math.round(left / 60)} min left`;
});

const baseName = (path: string) => path.split(/[\\/]/).pop() ?? path;
const outputName = computed(() => {
  if (status.value?.state === 'done' && status.value.mode === 'full' && status.value.fullOutputPath) return baseName(status.value.fullOutputPath);
  const typed = state.settings?.outputName?.trim();
  const name = typed || (song.value ? baseName(song.value.path).replace(/\.[^.]+$/, '') : 'video');
  return name.endsWith('.mp4') ? name : `${name}.mp4`;
});

const isFull = computed(() => status.value?.mode === 'full');
const title = computed(() => {
  const s = status.value;
  if (running.value) return isFull.value ? `Rendering ${outputName.value}` : 'Rendering the preview';
  if (s?.state === 'done' && isFull.value) return `Saved ${outputName.value}`;
  if (s?.state === 'failed') return isFull.value ? `${outputName.value} failed` : 'Preview failed';
  if (s?.state === 'cancelled') return isFull.value ? `${outputName.value} cancelled` : 'Preview cancelled';
  return `Render ${outputName.value}`;
});

const meta = computed(() => {
  void tick.value;
  if (status.value?.state === 'failed') return failureText.value;
  const parts: string[] = [];
  parts.push(isFull.value || !running.value ? 'full video' : 'preview');
  const shown = shownTracks.value.length;
  const heardOnly = usedTracks.value.length - shown;
  parts.push(`${shown} track${shown === 1 ? '' : 's'} shown${heardOnly > 0 ? `, ${heardOnly} heard only` : ''}`);
  if (running.value && state.runStartedAt) {
    const minutes = Math.floor((Date.now() - state.runStartedAt) / 60000);
    parts.push(minutes < 1 ? 'started just now' : `started ${minutes} min ago`);
  }
  return parts.join(' · ');
});

const clock = (seconds: number) => {
  if (!Number.isFinite(seconds)) return '';
  const s = Math.round(seconds);
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;
};

function when(iso: string) {
  const date = new Date(iso);
  const today = new Date();
  const days = Math.round((new Date(today.toDateString()).getTime() - new Date(date.toDateString()).getTime()) / 86400000);
  const time = date.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
  if (days === 0) return `today ${time}`;
  if (days === 1) return 'yesterday';
  return date.toLocaleDateString([], { day: 'numeric', month: 'short' });
}

function fileMeta(file: OutputFile) {
  const info = infoOf(file);
  const parts = info ? [clock(info.duration), `${info.width}×${info.height}`] : [];
  parts.push(megabytes(file.bytes).replace('.0 MB', ' MB'));
  return parts.filter(Boolean).join(' · ');
}

function playFirst() {
  if (files.value.length) playing.value = files.value[0].name;
}
</script>

<template>
  <div class="page">
    <section class="main-side">
      <div class="head">
        <span class="title text-truncate" :class="{ bad: status?.state === 'failed' }" :title="title">{{ title }}</span>
        <span class="meta text-truncate" :class="status?.state === 'failed' ? 'bad' : 'muted'">{{ meta }}</span>
        <v-spacer />
        <template v-if="running">
          <v-btn height="40" @click="cancelRender">Cancel</v-btn>
        </template>
        <template v-else-if="state.settings && song">
          <v-text-field v-model="state.settings.outputName" placeholder="File name (from the MIDI file)" suffix=".mp4"
            class="name-field" />
          <v-btn color="primary" variant="flat" height="40" @click="startRender(false)">Render full video</v-btn>
        </template>
      </div>
      <div v-if="!song" class="muted small mt-1">Open a MIDI file to render it.</div>

      <div class="overall">
        <span class="mono muted small">{{ running ? timeLeft : status?.state === 'done' ? 'finished' : '' }}</span>
        <span class="mono muted small">{{ running || status?.state === 'done' ? `${Math.round(fraction * 100)} %` : '' }}</span>
      </div>
      <div class="bar big"><div :style="{ width: `${(running || status?.state === 'done' ? fraction : 0) * 100}%` }" /></div>

      <div v-if="rows.length" class="steps">
        <div v-for="row in rows" :key="row.label" class="step" :class="row.state">
          <span class="dot" />
          <span class="label text-truncate" :title="row.label">{{ row.label }}</span>
          <div class="bar"><div :style="{ width: `${row.fraction * 100}%` }" /></div>
          <span class="value mono">{{ row.value }}</span>
        </div>
      </div>
      <div v-else class="steps empty faint small">The steps of a render appear here once it starts.</div>

      <div class="log-title">Log</div>
      <pre class="log mono">{{ status?.log?.length ? status.log.join('\n') : 'Nothing logged yet.' }}</pre>
    </section>

    <aside class="files-side panel-border-left">
      <div class="files-head">
        <span class="section-title">Finished videos</span>
        <v-spacer />
        <v-btn height="40" @click="openOutputFolder">Open output folder</v-btn>
      </div>
      <div class="screen">
        <video v-if="playing" ref="player" :key="playing" :src="`/api/output-file?name=${encodeURIComponent(playing)}`"
          controls autoplay />
        <button v-else class="play" :disabled="!files.length" title="Play the newest video" @click="playFirst">
          <v-icon :icon="mdiPlay" size="28" />
        </button>
      </div>
      <div class="files">
        <div v-for="file in files" :key="file.name" class="file" :class="{ selected: playing === file.name }"
          @click="playing = file.name">
          <div class="file-text">
            <div class="file-name text-truncate" :title="file.name">{{ file.name }}</div>
            <div class="file-meta mono">{{ fileMeta(file) }}</div>
          </div>
          <span class="file-date">{{ when(file.modified) }}</span>
        </div>
        <div v-if="!files.length" class="faint small pa-2">No videos in the output folder yet.</div>
      </div>
    </aside>
  </div>
</template>

<style scoped>
.page { display: grid; grid-template-columns: minmax(0, 1fr) clamp(380px, 26vw, 620px); grid-template-rows: minmax(0, 1fr); min-height: 0; overflow: hidden; }
.small { font-size: 12px; }

.main-side { display: flex; flex-direction: column; min-height: 0; overflow: hidden; padding: 24px 28px; }
.head { display: flex; align-items: center; gap: 14px; flex: none; min-width: 0; }
.title { font-size: 18px; font-weight: 600; flex: 0 1 auto; min-width: 0; }
.meta { font-size: 14px; flex: 0 1 auto; min-width: 0; }
.name-field { flex: 0 1 280px; min-width: 160px; }

.overall { display: flex; justify-content: space-between; margin-top: 20px; min-height: 18px; flex: none; }
.bar { height: 3px; background: #2a2c31; border-radius: 2px; overflow: hidden; }
.bar > div { height: 100%; background: var(--m-accent); border-radius: inherit; transition: width 0.4s; }
.bar.big { height: 8px; border-radius: 4px; margin-top: 6px; flex: none; }

.steps { margin-top: 18px; border: 1px solid var(--m-line); border-radius: 3px; flex: 0 1 auto; min-height: 0; overflow-y: auto; }
.steps.empty { padding: 16px; flex: none; }
.step {
  display: grid; grid-template-columns: 16px minmax(0, 1fr) clamp(120px, 14vw, 200px) 72px; gap: 0 18px; align-items: center;
  padding: 12px 16px; border-bottom: 1px solid var(--m-line); font-size: 14px;
}
.step:last-child { border-bottom: none; }
.dot { width: 11px; height: 11px; border-radius: 50%; justify-self: center; }
.step.done .dot { background: var(--m-good); }
.step.done .bar > div { background: var(--m-good); }
.step.running .dot { background: var(--m-accent); }
.step.waiting .dot { border: 1.5px solid var(--m-faint); }
.step.waiting .label { color: var(--m-muted); }
.value { text-align: right; font-size: 13px; color: var(--m-muted); }

.log-title { margin-top: 18px; margin-bottom: 6px; font-size: 14px; font-weight: 600; flex: none; }
.log {
  flex: 1 1 0; min-height: 80px; margin: 0; overflow: auto; white-space: pre-wrap; font-size: 13px; line-height: 1.75;
  color: var(--m-muted); background: #0c0d0f; border: 1px solid var(--m-line); border-radius: 3px; padding: 14px 16px;
}

.files-side { display: flex; flex-direction: column; min-height: 0; overflow: hidden; background: var(--m-panel); padding: 24px 24px 16px; }
.files-head { display: flex; align-items: center; flex: none; margin-bottom: 16px; }
.screen { flex: none; aspect-ratio: 16 / 9; max-height: 40%; background: #000; border: 1px solid var(--m-line); border-radius: 3px; overflow: hidden; display: grid; place-items: center; }
.screen video { width: 100%; height: 100%; object-fit: contain; display: block; }
.play {
  width: 60px; height: 60px; border-radius: 50%; border: 2px solid var(--m-text); color: var(--m-text);
  display: grid; place-items: center; background: transparent; cursor: pointer;
}
.play:disabled { opacity: 0.3; cursor: default; }
.play:not(:disabled):hover { border-color: var(--m-accent); color: var(--m-accent); }

.files { flex: 1 1 0; min-height: 0; overflow-y: auto; margin-top: 16px; }
.file { display: flex; align-items: center; gap: 12px; padding: 10px 14px; border-radius: 3px; cursor: pointer; }
.file:hover { background: rgba(255, 255, 255, 0.03); }
.file.selected { background: #202126; }
.file-text { flex: 1 1 auto; min-width: 0; }
.file-name { font-size: 14px; font-weight: 600; }
.file-meta { font-size: 12px; color: var(--m-muted); margin-top: 2px; }
.file-date { flex: none; font-size: 13px; color: var(--m-muted); }
</style>
