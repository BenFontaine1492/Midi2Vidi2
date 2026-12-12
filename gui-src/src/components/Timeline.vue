<script setup lang="ts">
// The notes of the used tracks over time, with the preview window: click to move the window there, drag to move it.
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { formatShortTime, isExcluded, parseExclusions } from '../lib/music';
import {
  previewSeconds, previewWindowText, schedulePreview, setPreviewStart, song, songLength, state, stretch, trackSettings,
  usedTracks,
} from '../store';

defineProps<{ height?: number }>();

const canvas = ref<HTMLCanvasElement>();
const size = ref({ width: 0, height: 0 });
/** The notes, drawn once per change of tracks or size; the window is drawn over a copy. */
let notesLayer: HTMLCanvasElement | null = null;
const AXIS_HEIGHT = 18;

const notesKey = computed(() => JSON.stringify([
  song.value?.path, size.value, stretch.value, songLength.value,
  usedTracks.value.map(t => [t.index, trackSettings(t.index).exclude]),
]));

function drawNotes() {
  const { width, height } = size.value;
  const ratio = window.devicePixelRatio || 1;
  notesLayer ??= document.createElement('canvas');
  notesLayer.width = Math.max(1, width * ratio);
  notesLayer.height = Math.max(1, height * ratio);
  const context = notesLayer.getContext('2d')!;
  context.setTransform(ratio, 0, 0, ratio, 0, 0);
  context.clearRect(0, 0, width, height);
  const length = songLength.value;
  if (!song.value || length <= 0 || !width) return;

  const factor = stretch.value;
  const plotHeight = height - AXIS_HEIGHT;
  const tracks = usedTracks.value;
  let low = 127, high = 0;
  for (const track of tracks) { low = Math.min(low, track.low); high = Math.max(high, track.high); }
  if (low > high) { low = 48; high = 84; }
  low -= 1; high += 1;
  const rowHeight = plotHeight / (high - low + 1);
  const x = (seconds: number) => seconds / length * width;
  const y = (pitch: number) => plotHeight - (pitch - low + 1) * rowHeight;

  for (const track of tracks) {
    const exclusions = parseExclusions(trackSettings(track.index).exclude) || [];
    context.fillStyle = track.color;
    for (const [start, end, pitch] of track.notes) {
      context.globalAlpha = exclusions.length && isExcluded(pitch, exclusions) ? 0.15 : 0.85;
      context.fillRect(x(start * factor), y(pitch), Math.max(1, x((end - start) * factor)), Math.max(1.5, rowHeight));
    }
  }
  context.globalAlpha = 1;

  // Time axis
  const step = [1, 2, 5, 10, 15, 30, 60, 120, 300, 600].find(s => s >= length / Math.max(1, width / 70)) || 1200;
  context.fillStyle = '#6f7178';
  context.font = '11px "IBM Plex Mono", monospace';
  context.textBaseline = 'top';
  for (let t = 0; t <= length; t += step) {
    context.fillRect(x(t), plotHeight, 1, 4);
    context.fillText(formatShortTime(t), x(t) + 3, plotHeight + 4);
  }
}

function draw() {
  const element = canvas.value;
  if (!element) return;
  const { width, height } = size.value;
  const ratio = window.devicePixelRatio || 1;
  element.width = Math.max(1, width * ratio);
  element.height = Math.max(1, height * ratio);
  const context = element.getContext('2d')!;
  context.setTransform(1, 0, 0, 1, 0, 0);
  context.clearRect(0, 0, element.width, element.height);
  if (notesLayer) context.drawImage(notesLayer, 0, 0);
  context.setTransform(ratio, 0, 0, ratio, 0, 0);

  const length = songLength.value;
  if (!song.value || length <= 0 || !state.settings) return;
  const plotHeight = height - AXIS_HEIGHT;
  const x = (seconds: number) => seconds / length * width;
  const start = x(state.settings.previewStart);
  const end = x(Math.min(length, state.settings.previewStart + previewSeconds.value));
  context.fillStyle = 'rgba(242, 169, 59, 0.14)';
  context.fillRect(start, 0, end - start, plotHeight);
  context.strokeStyle = '#f2a93b';
  context.lineWidth = 1.5;
  context.strokeRect(start + 0.75, 0.75, Math.max(2, end - start - 1.5), plotHeight - 1.5);
}

watch(notesKey, () => { drawNotes(); draw(); });
watch(() => [state.settings?.previewStart, previewSeconds.value], draw);

let observer: ResizeObserver | null = null;
onMounted(() => {
  observer = new ResizeObserver(([entry]) => {
    size.value = { width: Math.floor(entry.contentRect.width), height: Math.floor(entry.contentRect.height) };
  });
  observer.observe(canvas.value!);
});
onBeforeUnmount(() => observer?.disconnect());

// ---------- dragging the window ----------

let drag: { offset: number; startBefore: number } | null = null;

function pointerTime(event: PointerEvent) {
  const rect = canvas.value!.getBoundingClientRect();
  return (event.clientX - rect.left) / rect.width * songLength.value;
}

function onDown(event: PointerEvent) {
  if (!song.value || !state.settings) return;
  const time = pointerTime(event);
  const startBefore = state.settings.previewStart;
  if (time < startBefore || time > startBefore + previewSeconds.value) {
    setPreviewStart(time - previewSeconds.value / 2); // jump: center the window on the click
  }
  drag = { offset: time - state.settings.previewStart, startBefore };
  canvas.value!.setPointerCapture(event.pointerId);
}

function onMove(event: PointerEvent) {
  if (drag) setPreviewStart(pointerTime(event) - drag.offset);
}

function onUp() {
  if (!drag) return;
  const moved = state.settings?.previewStart !== drag.startBefore;
  drag = null;
  if (moved) schedulePreview();
}
</script>

<template>
  <section class="timeline" aria-label="Timeline">
    <div class="timeline-head">
      <span class="title">Timeline</span>
      <span>drag the window to choose what the preview plays</span>
      <span class="mono">{{ previewWindowText }} of {{ formatShortTime(songLength) }}</span>
      <span class="spacer" />
      <label v-if="state.settings" class="length">Preview-Length
        <input v-model.number="state.settings.previewLength" type="number" min="1" max="600" class="mono"> s
      </label>
    </div>
    <canvas ref="canvas" :style="height ? { height: height + 'px' } : undefined" @pointerdown="onDown" @pointermove="onMove"
      @pointerup="onUp" @pointercancel="onUp" />
  </section>
</template>

<style scoped>
.timeline { border: 1px solid var(--m-line); border-radius: 4px; background: var(--m-panel); }
.timeline-head {
  display: flex; align-items: center; gap: 12px; padding: 8px 12px; border-bottom: 1px solid var(--m-line);
  color: var(--m-muted); font-size: 12px; flex-wrap: wrap;
}
.title { color: var(--m-text); font-weight: 500; }
.spacer { flex: 1; }
.length { display: flex; align-items: center; gap: 6px; }
.length input {
  width: 52px; background: var(--m-field); color: var(--m-text); border: 1px solid var(--m-line-strong);
  border-radius: 3px; padding: 3px 5px; font-size: 12px; outline: none;
}
.length input:focus { border-color: var(--m-accent); }
canvas { display: block; width: calc(100% - 24px); height: clamp(120px, 24vh, 300px); margin: 8px 12px; cursor: pointer; touch-action: none; }
</style>
