import { computed, markRaw, nextTick, reactive, shallowRef, watch } from 'vue';
import { api, fetchJsonWithProgress, megabytes, postJson } from './lib/api';
import { formatTime, parseExclusions, trackColor } from './lib/music';
import {
  ENVELOPE_OFF, ENVELOPE_PRESETS, type Envelope, type Family, type TrackPreset,
  gmInstrumentName, isEnvelopeOff, sourceText, trackFamily, trackPreset,
} from './lib/instruments';
import { countMissing, parseTimestampValues } from './lib/timestamps';
import { noteName } from './lib/music';

// ---------- types ----------

export type Page = 'arrange' | 'mixer' | 'sound' | 'video' | 'recording' | 'output';

export interface TrackSettings extends Envelope {
  use: boolean;
  transpose: number;
  volume: number;
  exclude: string;
  hidePicture: boolean;
  /** Set by hand: the automatic settings leave it alone. */
  volumeEdited?: boolean;
  envelopeEdited?: boolean;
}

export interface Settings {
  transpose: number;
  sampleOffset: number;
  bpmOffset: number;
  includeDrums: boolean;
  chords: boolean;
  balanceChords: boolean;
  volumePresets: boolean;
  envelopePresets: boolean;
  holdLastFrame: boolean;
  maxSplitScreenHeight: string;
  previewHeight: string;
  badApplify: boolean;
  badAppleVideoPath: string;
  outputName: string;
  videoPath: string;
  timestampsPath: string;
  basePitch: number;
  previewStart: number;
  previewLength: number;
  selectedTrack: number | null;
  tracks: Record<string, TrackSettings>;
}

interface RawTrack {
  index: number;
  name: string;
  noteCount: number;
  range: string;
  channels: number[];
  program: number | null;
  drumNotes: number;
  notes: number[][];
}

export interface Track extends RawTrack {
  unnamed: boolean;
  nameFromProgram: boolean;
  color: string;
  preset: TrackPreset | null;
  /** How the instrument was identified, for the source icon (empty for drum tracks). */
  sourceText: string;
  family: Family;
  /** Every note is on the drum channel: heard with the drum kit, never shown. */
  drumOnly: boolean;
  /** Unnamed tracks without notes (tempo/settings tracks) are only counted, not listed. */
  hidden: boolean;
  /** End of the last note and lowest/highest pitch, in the original tempo. */
  end: number;
  low: number;
  high: number;
}

export interface Song {
  path: string;
  initialBpm: number;
  tempoChanges: number;
  tracks: Track[];
}

export interface RenderStep { label: string; fraction: number }

export interface RenderStatus {
  state: 'idle' | 'running' | 'done' | 'failed' | 'cancelled';
  mode: 'preview' | 'full' | null;
  version: number;
  log: string[];
  progress: { fraction: number; stage: string; steps: RenderStep[] } | null;
  hasPreview: boolean;
  fullOutputPath: string | null;
}

// ---------- defaults and storage ----------

const AUTO_PREVIEW_DELAY_MS = 600;

const DEFAULTS: Omit<Settings, 'tracks'> = {
  transpose: 12, sampleOffset: 0.06, bpmOffset: 0, includeDrums: true, chords: false, balanceChords: false,
  volumePresets: true, envelopePresets: false,
  holdLastFrame: false, maxSplitScreenHeight: '1080', previewHeight: '240', badApplify: false,
  badAppleVideoPath: 'assets/badapple.mp4', outputName: '',
  videoPath: 'assets/notes.mp4', timestampsPath: 'assets/notesTimestamps.txt', basePitch: 62, previewStart: 0,
  previewLength: 10, selectedTrack: null,
};

const TRACK_DEFAULTS: TrackSettings = { use: false, transpose: 0, volume: 1, exclude: '', hidePicture: false, ...ENVELOPE_OFF };

/** The instrument recording is the same for every MIDI file, so it is stored once instead of per file. */
const RECORDING_FIELDS = ['videoPath', 'timestampsPath', 'basePitch', 'badAppleVideoPath'] as const;
const RECORDING_KEY = 'midi2vidi:recording';
const storageKey = (path: string) => 'midi2vidi:' + path;

function readJson<T>(key: string): T | null {
  try { return JSON.parse(localStorage.getItem(key) || 'null') as T | null; } catch { return null; }
}

function loadSettings(path: string): Settings {
  const saved = readJson<Partial<Settings>>(storageKey(path)) || {};
  return { ...DEFAULTS, ...saved, ...(readJson<Partial<Settings>>(RECORDING_KEY) || {}), tracks: saved.tracks || {} } as Settings;
}

// ---------- state ----------

/** The loaded song. Shallow: its tracks hold millions of notes, which must not become reactive. */
export const song = shallowRef<Song | null>(null);

export const state = reactive({
  page: (localStorage.getItem('midi2vidi:page') as Page) || 'arrange',
  files: [] as string[],
  videos: [] as string[],
  /** The chosen MIDI file, also while it is still loading. */
  songPath: '',
  settings: null as Settings | null,
  /** Loading bar while a song is read: fraction null = still working on the server. */
  loading: null as { text: string; fraction: number | null } | null,
  songError: '',
  status: null as RenderStatus | null,
  autoPreview: localStorage.getItem('midi2vidi:autoPreview') !== 'false',
  /** Problem with an automatic preview, shown next to the preview instead of a message box. */
  autoMessage: '',
  /** The latest finished render, shown in the players. */
  result: null as { url: string; mode: 'preview' | 'full'; text: string } | null,
  /** When the running render started, for the time-left estimate. */
  runStartedAt: 0,
  notice: '',
  confirm: null as { message: string; resolve: (ok: boolean) => void } | null,
  /** The instrument recording's timestamps file, as edited on the Recording page. */
  timestamps: { text: '', dirty: false, loadedPath: null as string | null, message: '' },
  /** Bumped when a render starts, so players of finished files let go of them. */
  releaseCounter: 0,
});

watch(() => state.page, page => localStorage.setItem('midi2vidi:page', page));
watch(() => state.autoPreview, on => {
  localStorage.setItem('midi2vidi:autoPreview', String(on));
  if (on) schedulePreview();
});

/** The settings of the open song; only use while a song is open. */
export const settings = () => state.settings as Settings;

let saveTimer: number | undefined;
watch(() => state.settings, () => {
  clearTimeout(saveTimer);
  saveTimer = window.setTimeout(saveSettings, 150);
}, { deep: true });

function saveSettings() {
  const current = state.settings;
  if (!current) return;
  localStorage.setItem(RECORDING_KEY, JSON.stringify(Object.fromEntries(RECORDING_FIELDS.map(key => [key, current[key]]))));
  if (song.value) localStorage.setItem(storageKey(song.value.path), JSON.stringify(current));
}

export function trackSettings(index: number): TrackSettings {
  const tracks = settings().tracks;
  const existing = tracks[index];
  if (!existing) {
    tracks[index] = { ...TRACK_DEFAULTS };
    return tracks[index];
  }
  for (const [key, value] of Object.entries(TRACK_DEFAULTS)) {
    if ((existing as unknown as Record<string, unknown>)[key] === undefined) (existing as unknown as Record<string, unknown>)[key] = value;
  }
  return existing;
}

export function notify(message: string) {
  state.notice = message;
}

export function confirmDialog(message: string): Promise<boolean> {
  return new Promise(resolve => { state.confirm = { message, resolve }; });
}

// ---------- derived values ----------

/** Tracks that can be used (have notes). */
export const usableTracks = computed(() => song.value ? song.value.tracks.filter(t => t.noteCount > 0) : []);

export const usedTracks = computed(() => {
  const current = state.settings;
  return current ? usableTracks.value.filter(t => current.tracks[t.index]?.use) : [];
});

/** Tracks that get a tile in the video. */
export const shownTracks = computed(() =>
  usedTracks.value.filter(t => !t.drumOnly && !state.settings?.tracks[t.index]?.hidePicture));

/** Factor by which the tempo change stretches the song. */
export const stretch = computed(() => {
  if (!song.value || !state.settings) return 1;
  const bpm = song.value.initialBpm + state.settings.bpmOffset;
  return bpm > 0 ? song.value.initialBpm / bpm : 1;
});

export const songLength = computed(() => {
  if (!song.value) return 0;
  const tracks = usedTracks.value.length ? usedTracks.value : song.value.tracks;
  return Math.max(0, ...tracks.map(t => t.end)) * stretch.value;
});

export const previewSeconds = computed(() =>
  Math.min(600, Math.max(1, Number(state.settings?.previewLength) || DEFAULTS.previewLength)));

export const selectedTrack = computed(() => {
  const index = state.settings?.selectedTrack;
  if (!song.value || index === null || index === undefined) return null;
  return song.value.tracks.find(t => t.index === index && t.noteCount > 0) || null;
});

export function selectTrack(index: number | null) {
  settings().selectedTrack = index;
}

export function setPreviewStart(seconds: number) {
  const maxStart = Math.max(0, songLength.value - previewSeconds.value);
  settings().previewStart = Math.round(Math.min(Math.max(0, seconds || 0), maxStart) * 10) / 10;
}

export const previewWindowText = computed(() => {
  if (!state.settings) return '';
  const start = state.settings.previewStart;
  return `${formatTime(start)} – ${formatTime(Math.min(songLength.value, start + previewSeconds.value))}`;
});

/** Summary of the instrument recording for the Recording tab: ok, or what needs attention. */
export const recordingSummary = computed(() => {
  const text = state.timestamps.text;
  const { values, error } = parseTimestampValues(text);
  const current = state.settings;
  if (!(current?.videoPath || '').trim()) return { ok: false, text: 'Choose a video' };
  if (error) return { ok: false, text: 'Timestamps have an error' };
  if (!values.length) return { ok: false, text: 'No timestamps yet' };
  const base = Math.round(current?.basePitch ?? 62);
  const missing = countMissing(text);
  let summary = `${noteName(base)} – ${noteName(base + values.length - 1)} · ${values.length} notes`;
  if (missing) return { ok: false, text: `${summary} · ${missing} missing` };
  if (state.timestamps.dirty) return { ok: false, text: `${summary} · not saved` };
  return { ok: true, text: summary };
});

// ---------- automatic settings ----------

/**
 * Sets volume and envelope of every track that was not changed by hand: to the automatic settings while they are
 * on, back to neutral while they are off.
 */
export function applyInstrumentPresets() {
  if (!song.value || !state.settings) return;
  for (const track of song.value.tracks) {
    if (track.drumNotes > 0) continue;
    const s = trackSettings(track.index);
    // Settings saved before the presets existed: anything not neutral was set by hand.
    s.volumeEdited ??= Number(s.volume) !== 1;
    s.envelopeEdited ??= !isEnvelopeOff(s);
    const preset = track.preset;
    if (!s.volumeEdited) s.volume = state.settings.volumePresets && preset ? preset.volume : 1;
    if (!s.envelopeEdited) {
      Object.assign(s, state.settings.envelopePresets && preset?.envelope ? ENVELOPE_PRESETS[preset.envelope] : ENVELOPE_OFF);
    }
  }
}

/** Volume back to automatic for one track (or all tracks when index is null). */
export function resetHandChanges(index: number | null, what: 'volume' | 'envelope' | 'both' = 'both') {
  if (!song.value) return;
  for (const track of song.value.tracks) {
    if (index !== null && track.index !== index) continue;
    const s = trackSettings(track.index);
    if (what !== 'envelope') s.volumeEdited = false;
    if (what !== 'volume') s.envelopeEdited = false;
  }
  applyInstrumentPresets();
}

watch(() => [state.settings?.volumePresets, state.settings?.envelopePresets], () => applyInstrumentPresets());

// ---------- loading ----------

export async function loadFileList(selectPath?: string) {
  const { midiFiles } = await api<{ midiFiles: string[] }>('/api/files');
  state.files = midiFiles;
  // Without any MIDI file the recording can still be set up.
  if (!midiFiles.length) state.settings ??= loadSettings('');
  const wanted = selectPath || localStorage.getItem('midi2vidi:lastFile') || '';
  await openSong(midiFiles.includes(wanted) ? wanted : midiFiles[0]);
}

export async function loadVideoList() {
  try {
    state.videos = (await api<{ videos: string[] }>('/api/recordings')).videos;
  } catch { /* the list is only a convenience */ }
}

export async function openSong(path: string | undefined) {
  if (!path) return;
  localStorage.setItem('midi2vidi:lastFile', path);
  state.songPath = path;
  song.value = null;
  state.settings = loadSettings(path);
  await reloadSong(path);
  loadTimestamps();
}

let songLoadId = 0;
let suppressAutoPreview = false;

function enrichTracks(tracks: RawTrack[]): Track[] {
  return tracks.map(raw => {
    const unnamed = raw.name === '(unnamed)';
    const instrument = gmInstrumentName(raw.program);
    const nameFromProgram = unnamed && !!instrument;
    const identity = { name: nameFromProgram ? instrument! : raw.name, unnamed, nameFromProgram, program: raw.program };
    const drumOnly = raw.drumNotes > 0 && raw.drumNotes >= raw.noteCount;
    const preset = raw.drumNotes > 0 ? null : trackPreset(identity, raw.notes);
    let end = 0, low = 127, high = 0;
    for (const note of raw.notes) {
      if (note[1] > end) end = note[1];
      if (note[2] < low) low = note[2];
      if (note[2] > high) high = note[2];
    }
    return {
      ...raw,
      ...identity,
      notes: markRaw(raw.notes),
      color: trackColor(raw.index),
      preset,
      sourceText: preset ? sourceText(identity, preset) : '',
      family: trackFamily(identity, preset, drumOnly),
      drumOnly,
      hidden: raw.noteCount === 0 && !raw.drumNotes && unnamed,
      end, low, high,
    };
  });
}

export async function reloadSong(path: string) {
  const loadId = ++songLoadId;
  const stale = () => loadId !== songLoadId;
  state.songError = '';
  try {
    state.loading = { text: 'Reading MIDI file…', fraction: null };
    const loaded = await fetchJsonWithProgress<Omit<Song, 'tracks'> & { tracks: RawTrack[] }>(
      `/api/midi?path=${encodeURIComponent(path)}&includeDrums=${settings().includeDrums}`,
      (received, total) => {
        if (stale()) return;
        state.loading = total > 0
          ? { text: `Loading notes… ${megabytes(received)} / ${megabytes(total)}`, fraction: received / total }
          : { text: `Loading notes… ${megabytes(received)}`, fraction: null };
      });
    if (stale()) return;
    // Let the browser paint the message before the (possibly long) work on millions of notes.
    state.loading = { text: 'Drawing tracks…', fraction: 1 };
    await new Promise(resolve => requestAnimationFrame(() => setTimeout(resolve)));
    if (stale()) return;
    suppressAutoPreview = true; // opening a song does not start a preview by itself
    song.value = markRaw({ ...loaded, tracks: enrichTracks(loaded.tracks) });
  } catch (error) {
    if (stale()) return;
    state.loading = null;
    song.value = null;
    state.songError = (error as Error).message;
    return;
  }

  for (const track of song.value.tracks) trackSettings(track.index); // the pages read them while rendering
  if (usedTracks.value.length === 0) {
    const first = song.value.tracks.find(t => t.noteCount > 0);
    if (first) trackSettings(first.index).use = true;
  }
  applyInstrumentPresets();
  setPreviewStart(settings().previewStart);
  state.loading = null;
  // The changes of loading are no reason for a preview; changes after this are.
  await nextTick();
  suppressAutoPreview = false;
}

watch(() => [state.settings, state.settings?.includeDrums] as const, ([nowSettings], [beforeSettings]) => {
  // Only a change within the same song: opening another song loads it anyway.
  if (!nowSettings || nowSettings !== beforeSettings || !song.value) return;
  reloadSong(song.value.path).then(() => schedulePreview());
});

export async function uploadMidi(file: File) {
  try {
    const result = await api<{ path: string }>(`/api/upload?name=${encodeURIComponent(file.name)}`, { method: 'POST', body: file });
    await loadFileList(result.path);
  } catch (error) {
    notify((error as Error).message);
  }
}

/** Back to the defaults for this file; the instrument recording is shared by all files, so it is kept. */
export async function resetSongSettings() {
  if (!song.value || !state.settings) return;
  const recording = Object.fromEntries(RECORDING_FIELDS.map(key => [key, state.settings![key]]));
  state.settings = { ...DEFAULTS, ...recording, tracks: {} } as Settings;
  await reloadSong(song.value.path);
  schedulePreview();
}

// ---------- timestamps of the instrument recording ----------

export async function loadTimestamps(force = false) {
  const path = (state.settings?.timestampsPath || '').trim();
  const ts = state.timestamps;
  if (!path || (!force && (ts.dirty || path === ts.loadedPath))) return;
  try {
    const result = await api<{ text: string; exists: boolean }>(`/api/timestamps?path=${encodeURIComponent(path)}`);
    ts.text = result.text;
    ts.loadedPath = path;
    ts.dirty = false;
    ts.message = result.exists ? '' : 'New file: it is created when you save.';
  } catch (error) {
    ts.loadedPath = null;
    ts.message = (error as Error).message;
  }
}

export async function saveTimestamps() {
  const path = (settings().timestampsPath || '').trim();
  const ts = state.timestamps;
  try {
    const result = await postJson<{ path: string; count: number }>('/api/timestamps', { path, text: ts.text });
    ts.dirty = false;
    ts.loadedPath = path;
    ts.message = `Saved ${result.count} notes to ${result.path}.`;
    schedulePreview();
  } catch (error) {
    ts.message = (error as Error).message;
  }
}

// ---------- rendering ----------

/** Why the current settings cannot be rendered, or null. */
export function renderProblem(): string | null {
  const tracks = usedTracks.value;
  if (!song.value || !state.settings) return 'Open a MIDI file first.';
  if (tracks.length === 0) return 'Select at least one track.';
  if (shownTracks.value.length === 0) return 'Every used track is sound only: show at least one track.';
  for (const track of tracks) {
    if (parseExclusions(trackSettings(track.index).exclude) === null) {
      return `${track.name}: unknown note in "Exclude notes". Use names like G3, F#2 or Bb.`;
    }
  }
  if (song.value.initialBpm + state.settings.bpmOffset <= 0) return 'The tempo change makes the tempo 0 or less.';
  return null;
}

function buildRequest(preview: boolean) {
  const s = settings();
  return {
    midiPath: song.value!.path,
    preview,
    previewStart: s.previewStart,
    transpose: Math.round(s.transpose),
    sampleOffset: Number(s.sampleOffset) || 0,
    bpmOffset: Number(s.bpmOffset) || 0,
    includeDrums: s.includeDrums,
    chords: s.chords,
    balanceChords: s.chords && s.balanceChords,
    holdLastFrame: s.holdLastFrame,
    maxSplitScreenHeight: Number(s.maxSplitScreenHeight),
    previewHeight: Number(s.previewHeight),
    badApplify: s.badApplify,
    badAppleVideoPath: s.badAppleVideoPath,
    previewLength: previewSeconds.value,
    outputName: s.outputName,
    videoPath: s.videoPath,
    timestampsPath: s.timestampsPath,
    basePitch: Math.round(s.basePitch),
    tracks: usedTracks.value.map(track => {
      const t = trackSettings(track.index);
      return {
        index: track.index, transpose: Math.round(Number(t.transpose) || 0), volume: Number(t.volume), exclude: t.exclude,
        attack: t.attack / 1000, decay: t.decay / 1000, sustain: t.sustain / 100, release: t.release / 1000,
        hidePicture: !!t.hidePicture,
      };
    }),
  };
}

/** Everything that changes how the preview looks or sounds; a change starts an automatic preview. */
const previewKey = computed(() => {
  if (!song.value || !state.settings || renderProblem()) return '';
  const { outputName: _ignored, ...request } = buildRequest(true);
  return JSON.stringify(request);
});

watch(previewKey, (now, before) => {
  if (!suppressAutoPreview && now && now !== before) schedulePreview();
});

let autoPreviewTimer: number | undefined;
let pendingPreview = false;
let previewText = '';

/** Renders a new preview shortly after the last change; a running preview is cancelled and started again. */
export function schedulePreview() {
  if (!song.value || !state.autoPreview) return;
  clearTimeout(autoPreviewTimer);
  autoPreviewTimer = window.setTimeout(runAutoPreview, AUTO_PREVIEW_DELAY_MS);
}

function runAutoPreview() {
  if (state.status?.state === 'running') {
    // A full render is never interrupted: the preview follows once it is done.
    pendingPreview = true;
    if (state.status.mode === 'preview') postJson('/api/cancel').catch(() => { });
    return;
  }
  startRender(true, true);
}

/**
 * @param auto true for an automatic preview after a change: problems are shown next to the preview instead of a
 *             message, and a render that is still running makes it wait instead of failing.
 */
export async function startRender(preview: boolean, auto = false) {
  const problem = renderProblem();
  if (problem) {
    if (auto) state.autoMessage = problem; else notify(problem);
    return;
  }
  state.autoMessage = '';
  if (preview) {
    clearTimeout(autoPreviewTimer);
    previewText = `Preview ${previewWindowText.value}`;
  }

  // Let go of the shown videos, so the server can replace or delete the files.
  state.result = null;
  state.releaseCounter++;
  try {
    await postJson('/api/render', buildRequest(preview));
    state.runStartedAt = Date.now();
    if (state.status) { state.status.state = 'running'; state.status.mode = preview ? 'preview' : 'full'; }
  } catch (error) {
    const message = (error as Error).message;
    if (auto && /already running/.test(message)) pendingPreview = true;
    else if (auto) state.autoMessage = message;
    else notify(message);
  }
  pollStatus();
}

export function cancelRender() {
  postJson('/api/cancel').catch(() => { });
}

export function openOutputFolder() {
  postJson('/api/open-output-folder').catch(() => { });
}

let shownVersion = -1;
let polling = false;

export async function pollStatus() {
  if (polling) return;
  polling = true;
  try {
    for (;;) {
      let status: RenderStatus;
      try {
        status = await api<RenderStatus>('/api/status');
      } catch {
        await new Promise(resolve => setTimeout(resolve, 2000));
        continue;
      }
      showStatus(status);
      if (status.state !== 'running') break;
      await new Promise(resolve => setTimeout(resolve, 400));
    }
  } finally {
    polling = false;
  }
}

function showStatus(status: RenderStatus) {
  const wasRunning = state.status?.state === 'running';
  if (status.state === 'running' && !wasRunning && !state.runStartedAt) state.runStartedAt = Date.now();
  state.status = status;
  if (status.state !== 'running') {
    state.runStartedAt = 0;
    if (pendingPreview) {
      pendingPreview = false;
      startRender(true, true);
      return;
    }
  }
  if (status.state === 'done' && status.version !== shownVersion && status.mode) {
    shownVersion = status.version;
    state.result = {
      url: `/api/video/${status.mode}?v=${status.version}`,
      mode: status.mode,
      text: status.mode === 'preview' ? previewText || 'Preview' : `Saved: ${status.fullOutputPath}`,
    };
  }
}

/** Seconds left in the running render, estimated from how fast the bar moved so far; null when unknown. */
export function estimateSecondsLeft(): number | null {
  const fraction = state.status?.progress?.fraction ?? 0;
  if (state.status?.state !== 'running' || !state.runStartedAt || fraction < 0.05) return null;
  const elapsed = (Date.now() - state.runStartedAt) / 1000;
  return Math.max(0, elapsed * (1 - fraction) / fraction);
}

/** The last line that tells why a render failed. */
export const failureText = computed(() => {
  const lines = (state.status?.log || []).filter(line => line.trim());
  return lines.find(line => line.startsWith('Error:')) || lines[lines.length - 1] || 'Failed';
});

// ---------- start ----------

export async function start() {
  await Promise.all([loadFileList().catch(error => notify((error as Error).message)), loadVideoList()]);
  pollStatus();
}
