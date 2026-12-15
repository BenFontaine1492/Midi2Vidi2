<script setup lang="ts">
// Play the default recording like an instrument: the computer keyboard (laid out like a tracker/DAW: Z-row and
// Q-row) or the mouse plays the piano, and the video shows the recorded note for as long as it is held.
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue';
import { mdiArrowLeft, mdiChevronLeft, mdiChevronRight } from '@mdi/js';
import { noteName } from '../lib/music';
import { parseTimestampValues } from '../lib/timestamps';
import { state } from '../store';

const emit = defineEmits<{ close: [] }>();

const SAMPLE_RATE = 48000;
const CHANNELS = 2;
const ATTACK = 0.005;
const RELEASE = 0.15;
/** Fade where the recording of a note runs out, so it does not click. */
const END_FADE = 0.02;

/** Semitones above the C of the lower row, by physical key (event.code), so every keyboard layout works the same. */
const KEY_MAP: Record<string, number> = {
  KeyZ: 0, KeyS: 1, KeyX: 2, KeyD: 3, KeyC: 4, KeyV: 5, KeyG: 6, KeyB: 7, KeyH: 8, KeyN: 9, KeyJ: 10, KeyM: 11,
  Comma: 12, KeyL: 13, Period: 14, Semicolon: 15, Slash: 16,
  KeyQ: 12, Digit2: 13, KeyW: 14, Digit3: 15, KeyE: 16, KeyR: 17, Digit5: 18, KeyT: 19, Digit6: 20, KeyY: 21,
  Digit7: 22, KeyU: 23, KeyI: 24, Digit9: 25, KeyO: 26, Digit0: 27, KeyP: 28, BracketLeft: 29, Equal: 30,
  BracketRight: 31,
};

// ---------- the recording ----------

const recording = computed(() => state.recordings[0]);
const videoPath = computed(() => recording.value?.videoPath.trim() ?? '');
const videoUrl = computed(() => videoPath.value ? `/api/recording?path=${encodeURIComponent(videoPath.value)}` : '');
const timestamps = computed(() => {
  const text = state.timestampTexts[recording.value?.timestampsPath.trim() ?? ''];
  return text ? parseTimestampValues(text).values : [];
});
const basePitch = computed(() => Math.round(recording.value?.basePitch ?? 60));
const lowest = computed(() => basePitch.value);
const highest = computed(() => basePitch.value + timestamps.value.length - 1);
/** Same shift as the render: skips the pick attack. */
const sampleOffset = computed(() => Number(state.settings?.sampleOffset) || 0);

const audio = ref<{ context: AudioContext; output: AudioNode; buffer: AudioBuffer } | null>(null);
const loadMessage = ref('');

/** Only the recorded notes can be played. */
const isRecorded = (pitch: number) => timestamps.value.length > 0 && pitch >= lowest.value && pitch <= highest.value;

/** Where the recording of a note is in the video, in seconds. */
function windowOf(pitch: number) {
  const duration = audio.value?.buffer.duration;
  if (!isRecorded(pitch) || !duration) return null;
  const index = pitch - basePitch.value;
  const at = (k: number) => Math.min(Math.max(timestamps.value[k] + sampleOffset.value, 0), duration);
  const start = at(index);
  const end = index + 1 < timestamps.value.length ? at(index + 1) : duration;
  return end > start ? { start, end } : null;
}

let loadId = 0;
async function loadSound() {
  const id = ++loadId;
  audio.value?.context.close();
  audio.value = null;
  if (!videoPath.value) {
    loadMessage.value = 'The default recording has no video yet (Recordings page).';
    return;
  }
  loadMessage.value = 'Loading the sound…';
  try {
    const response = await fetch(
      `/api/recording-audio?path=${encodeURIComponent(videoPath.value)}&rate=${SAMPLE_RATE}&channels=${CHANNELS}`);
    if (!response.ok) {
      let message = `${response.status} ${response.statusText}`;
      try { message = (await response.json()).error || message; } catch { /* not JSON */ }
      throw new Error(message);
    }
    const bytes = await response.arrayBuffer();
    if (id !== loadId) return;
    const samples = new Int16Array(bytes, 0, Math.floor(bytes.byteLength / 2));
    const frames = Math.floor(samples.length / CHANNELS);
    const context = new AudioContext({ sampleRate: SAMPLE_RATE });
    const buffer = context.createBuffer(CHANNELS, Math.max(1, frames), SAMPLE_RATE);
    for (let channel = 0; channel < CHANNELS; channel++) {
      const data = buffer.getChannelData(channel);
      for (let frame = 0; frame < frames; frame++) data[frame] = samples[frame * CHANNELS + channel] / 32768;
    }
    // Chords of loud notes would clip: a gentle compressor keeps them in range.
    const compressor = context.createDynamicsCompressor();
    compressor.threshold.value = -10;
    compressor.ratio.value = 6;
    compressor.connect(context.destination);
    const output = context.createGain();
    output.gain.value = 0.8;
    output.connect(compressor);
    audio.value = { context, output, buffer };
    loadMessage.value = '';
  } catch (error) {
    if (id === loadId) loadMessage.value = `The sound could not be loaded: ${(error as Error).message}`;
  }
}
watch(videoPath, loadSound);

// ---------- playing ----------

interface Voice { source: AudioBufferSourceNode; gain: GainNode; start: number; end: number; pressedAt: number }
const voices = new Map<number, Voice>();
/** Held pitches, oldest first: the video shows the newest. */
const held = reactive<number[]>([]);
/** Which pitch each held computer key plays, so changing the octave while holding releases the right note. */
const keyPitches = new Map<string, number>();
let mousePitch: number | null = null;

function press(pitch: number) {
  const sound = audio.value;
  const span = windowOf(pitch);
  if (!sound || !span) return;
  release(pitch, true);
  sound.context.resume();
  const now = sound.context.currentTime;
  const length = span.end - span.start;
  const source = sound.context.createBufferSource();
  source.buffer = sound.buffer;
  const gain = sound.context.createGain();
  gain.gain.setValueAtTime(0, now);
  gain.gain.linearRampToValueAtTime(1, now + ATTACK);
  const fadeAt = now + Math.max(ATTACK, length - END_FADE);
  gain.gain.setValueAtTime(1, fadeAt);
  gain.gain.linearRampToValueAtTime(0, fadeAt + END_FADE);
  source.connect(gain).connect(sound.output);
  source.start(now, span.start, length);
  voices.set(pitch, { source, gain, ...span, pressedAt: performance.now() });
  held.push(pitch);
  showVideo();
}

/** quiet: the note is played again at once, so the picture does not change in between. */
function release(pitch: number, quiet = false) {
  const voice = voices.get(pitch);
  if (voice && audio.value) {
    const now = audio.value.context.currentTime;
    voice.gain.gain.cancelScheduledValues(now);
    voice.gain.gain.setValueAtTime(voice.gain.gain.value, now);
    voice.gain.gain.linearRampToValueAtTime(0, now + RELEASE);
    try { voice.source.stop(now + RELEASE + 0.01); } catch { /* already stopped */ }
  }
  voices.delete(pitch);
  const index = held.indexOf(pitch);
  if (index !== -1) held.splice(index, 1);
  if (!quiet) showVideo();
}

function releaseAll() {
  for (const pitch of [...voices.keys()]) release(pitch);
  keyPitches.clear();
  mousePitch = null;
}

// ---------- the picture ----------

const video = ref<HTMLVideoElement>();
const shown = ref<{ pitch: number; start: number; end: number } | null>(null);
/** The voice in the picture: pressing the same note again starts its picture again. */
let shownVoice: Voice | null = null;
const videoTime = ref(0);
let frameRequest = 0;

function showVideo() {
  const element = video.value;
  const pitch = held[held.length - 1];
  const voice = pitch === undefined ? undefined : voices.get(pitch);
  if (!element || !voice) {
    shown.value = null;
    shownVoice = null;
    element?.pause();
    return;
  }
  if (shownVoice === voice) return;
  shownVoice = voice;
  shown.value = { pitch, start: voice.start, end: voice.end };
  // Pick up where this note's sound is by now (it may have been held under a newer one).
  const elapsed = (performance.now() - voice.pressedAt) / 1000;
  element.currentTime = Math.min(voice.start + elapsed, Math.max(voice.start, voice.end - 0.05));
  element.play().catch(() => { });
}

/** Stops the picture at the end of the note's recording, and keeps the time display current. */
function tick() {
  const element = video.value;
  if (element && shown.value) {
    videoTime.value = element.currentTime;
    if (!element.paused && element.currentTime >= shown.value.end - 0.04) element.pause();
  }
  frameRequest = requestAnimationFrame(tick);
}

// ---------- the keyboard ----------

/** MIDI pitch of the C on the Z key: the lowest C of the recording, so the keys start on a playable octave. */
const lowerC = ref(60);
watch(lowest, low => { lowerC.value = Math.ceil(low / 12) * 12; }, { immediate: true });

function shiftOctave(by: number) {
  lowerC.value = Math.min(96, Math.max(0, lowerC.value + by * 12));
}

const layoutLabels = ref<Map<string, string> | null>(null);
const keyLabel = (code: string) =>
  (layoutLabels.value?.get(code) ?? code.replace(/^Key|^Digit/, '')
    .replace('Comma', ',').replace('Period', '.').replace('Semicolon', ';').replace('Slash', '/')
    .replace('BracketLeft', '[').replace('BracketRight', ']').replace('Equal', '=')).toUpperCase();

/** Computer keys per pitch, for the labels on the piano. */
const labelsByPitch = computed(() => {
  const result = new Map<number, string[]>();
  for (const [code, step] of Object.entries(KEY_MAP)) {
    const pitch = lowerC.value + step;
    result.set(pitch, [...(result.get(pitch) ?? []), keyLabel(code)]);
  }
  return result;
});

const BLACK = new Set([1, 3, 6, 8, 10]);
const isBlack = (pitch: number) => BLACK.has(((pitch % 12) + 12) % 12);

/** The recorded notes; a recording that starts or ends on a black key gets the white key next to it (silent). */
const pianoKeys = computed(() => {
  let from = timestamps.value.length ? lowest.value : 60;
  let to = timestamps.value.length ? highest.value : 71;
  if (isBlack(from)) from--;
  if (isBlack(to)) to++;
  const whites: number[] = [];
  const blacks: { pitch: number; left: number }[] = [];
  for (let pitch = from; pitch <= to; pitch++) {
    if (isBlack(pitch)) blacks.push({ pitch, left: whites.length });
    else whites.push(pitch);
  }
  return { whites, blacks: blacks.map(black => ({ ...black, left: black.left / whites.length * 100 })), count: whites.length };
});

function keyClass(pitch: number) {
  return { down: held.includes(pitch), silent: !isRecorded(pitch) };
}

function onKeyDown(event: KeyboardEvent) {
  if (event.ctrlKey || event.metaKey || event.altKey) return;
  if ((event.target as HTMLElement | null)?.closest('input, textarea, [contenteditable]')) return;
  if (event.code === 'Escape') {
    emit('close');
    return;
  }
  if (event.code === 'ArrowLeft' || event.code === 'ArrowRight') {
    event.preventDefault();
    shiftOctave(event.code === 'ArrowLeft' ? -1 : 1);
    return;
  }
  const step = KEY_MAP[event.code];
  if (step === undefined) return;
  event.preventDefault();
  if (event.repeat || keyPitches.has(event.code)) return;
  const pitch = lowerC.value + step;
  keyPitches.set(event.code, pitch);
  press(pitch);
}

function onKeyUp(event: KeyboardEvent) {
  const pitch = keyPitches.get(event.code);
  if (pitch === undefined) return;
  keyPitches.delete(event.code);
  // The same note may still be held by its other key (Q-row and Z-row overlap).
  if (![...keyPitches.values()].includes(pitch) && mousePitch !== pitch) release(pitch);
}

function onPointerDown(pitch: number) {
  if (mousePitch !== null) release(mousePitch);
  mousePitch = pitch;
  press(pitch);
}

function onPointerEnter(pitch: number, event: PointerEvent) {
  // Sliding over the keys with the button held plays them one after another.
  if (mousePitch === null || !(event.buttons & 1) || pitch === mousePitch) return;
  onPointerDown(pitch);
}

function onPointerUp() {
  if (mousePitch === null) return;
  const pitch = mousePitch;
  mousePitch = null;
  if (![...keyPitches.values()].includes(pitch)) release(pitch);
}

onMounted(() => {
  loadSound();
  window.addEventListener('keydown', onKeyDown);
  window.addEventListener('keyup', onKeyUp);
  window.addEventListener('pointerup', onPointerUp);
  window.addEventListener('blur', releaseAll);
  frameRequest = requestAnimationFrame(tick);
  const keyboard = (navigator as Navigator & { keyboard?: { getLayoutMap?: () => Promise<Map<string, string>> } }).keyboard;
  keyboard?.getLayoutMap?.().then(map => { layoutLabels.value = new Map(map); }).catch(() => { });
});

onBeforeUnmount(() => {
  window.removeEventListener('keydown', onKeyDown);
  window.removeEventListener('keyup', onKeyUp);
  window.removeEventListener('pointerup', onPointerUp);
  window.removeEventListener('blur', releaseAll);
  cancelAnimationFrame(frameRequest);
  loadId++;
  audio.value?.context.close();
});

const shownText = computed(() => shown.value ? noteName(shown.value.pitch) : '');
</script>

<template>
  <div class="keys-page">
    <div class="top">
      <v-btn :icon="mdiArrowLeft" variant="text" size="small" title="Back (Esc)" @click="emit('close')" />
      <span class="title">{{ recording?.name || 'Recording' }}</span>
      <span class="muted mono">{{ timestamps.length ? `${noteName(lowest)} – ${noteName(highest)}` : 'no timestamps yet' }}</span>
      <span class="spacer" />
      <span class="muted">Octave</span>
      <v-btn :icon="mdiChevronLeft" variant="text" size="small" title="Octave down (←)" @click="shiftOctave(-1)" />
      <span class="mono">{{ noteName(lowerC) }}</span>
      <v-btn :icon="mdiChevronRight" variant="text" size="small" title="Octave up (→)" @click="shiftOctave(1)" />
    </div>

    <div class="stage">
      <video ref="video" :src="videoUrl || undefined" muted playsinline preload="auto" :class="{ hidden: !shown }" />
      <div v-if="loadMessage" class="overlay muted">{{ loadMessage }}</div>
      <div v-else-if="!shown" class="overlay muted">Play with the keys Z–/ and Q–], or click the piano</div>
      <div v-if="shown" class="readout mono">
        <span class="note">{{ shownText }}</span>
        <span>{{ videoTime.toFixed(3) }} s</span>
        <span class="muted">{{ shown.start.toFixed(3) }} – {{ shown.end.toFixed(3) }}</span>
      </div>
    </div>

    <div class="piano" @contextmenu.prevent>
      <div class="keys">
        <div v-for="pitch in pianoKeys.whites" :key="pitch" class="white" :class="keyClass(pitch)"
          @pointerdown.prevent="onPointerDown(pitch)" @pointerenter="onPointerEnter(pitch, $event)">
          <span class="label mono">{{ labelsByPitch.get(pitch)?.join(' ') }}</span>
          <span v-if="pitch % 12 === 0" class="name mono">{{ noteName(pitch) }}</span>
        </div>
        <div v-for="key in pianoKeys.blacks" :key="key.pitch" class="black" :class="keyClass(key.pitch)"
          :style="{ left: `calc(${key.left}% - ${50 / pianoKeys.count * 0.6}%)`, width: `${100 / pianoKeys.count * 0.6}%` }"
          @pointerdown.prevent="onPointerDown(key.pitch)" @pointerenter="onPointerEnter(key.pitch, $event)">
          <span class="label mono">{{ labelsByPitch.get(key.pitch)?.join(' ') }}</span>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.keys-page { display: flex; flex-direction: column; height: 100%; user-select: none; }
.top { display: flex; align-items: center; gap: 10px; padding: 6px 16px; border-bottom: 1px solid var(--m-line); }
.title { font-weight: 600; }
.spacer { flex: 1; }
.stage { position: relative; flex: 1; min-height: 0; background: #000; display: flex; align-items: center; justify-content: center; }
.stage video { max-width: 100%; max-height: 100%; }
.stage video.hidden { visibility: hidden; }
.overlay { position: absolute; inset: 0; display: flex; align-items: center; justify-content: center; text-align: center; padding: 24px; }
.readout {
  position: absolute; left: 16px; bottom: 12px; display: flex; gap: 14px; align-items: baseline;
  padding: 6px 10px; border-radius: 6px; background: rgba(0, 0, 0, 0.6); font-size: 13px;
}
.readout .note { color: var(--m-accent); font-size: 18px; font-weight: 600; }
.piano { height: 190px; flex: none; padding: 0 16px 16px; background: var(--m-panel); touch-action: none; }
.keys { position: relative; display: flex; height: 100%; }
.white {
  position: relative; flex: 1; box-sizing: border-box; border-right: 1px solid var(--m-panel); background: #e9e9e4; border-radius: 0 0 5px 5px;
  display: flex; flex-direction: column; justify-content: flex-end; align-items: center; padding-bottom: 6px; gap: 2px;
  color: #55575d; cursor: pointer;
}
.black {
  position: absolute; top: 0; height: 60%; z-index: 1; background: #1b1c1f; border: 1px solid #000;
  border-radius: 0 0 4px 4px; display: flex; flex-direction: column; justify-content: flex-end; align-items: center;
  padding-bottom: 5px; color: #b9bbc1; cursor: pointer;
}
.white.silent, .black.silent { opacity: 0.35; cursor: default; }
.white.down, .black.down { background: var(--m-accent); color: #1b1c1f; }
.label { font-size: 10px; opacity: 0.8; }
.name { font-size: 10px; }
</style>
