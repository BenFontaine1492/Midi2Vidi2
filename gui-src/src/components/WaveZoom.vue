<script setup lang="ts">
// A close-up of the sound around one note: the amber line is its start. Click or drag to move the line, scroll to
// zoom, Shift+scroll to move along the recording.
import { onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { MAX_SPAN, MIN_SPAN, type Waveform, peaks } from '../lib/waveform';

const props = defineProps<{
  wave: Waveform | null;
  start: number;
  span: number;
  line: number | null;
  suggestion: number | null;
  playhead: number;
  /** Start times of the other notes, drawn as thin lines. */
  others: number[];
}>();
const emit = defineEmits<{
  line: [time: number];
  view: [start: number, span: number];
}>();

const canvas = ref<HTMLCanvasElement>();
const RULER = 22;

function tickStep(span: number, width: number) {
  const wanted = span / Math.max(1, width / 90);
  return [0.001, 0.002, 0.005, 0.01, 0.02, 0.05, 0.1, 0.2, 0.5, 1, 2].find(step => step >= wanted) ?? 5;
}

function draw() {
  const element = canvas.value;
  if (!element) return;
  const ratio = window.devicePixelRatio || 1;
  const width = element.clientWidth, height = element.clientHeight;
  element.width = Math.max(1, width * ratio);
  element.height = Math.max(1, height * ratio);
  const context = element.getContext('2d')!;
  context.setTransform(ratio, 0, 0, ratio, 0, 0);
  context.clearRect(0, 0, width, height);
  const wave = props.wave;
  if (!wave || !width) return;

  const plot = height - RULER;
  const middle = plot / 2;
  const x = (time: number) => (time - props.start) / props.span * width;
  const columns = Math.floor(width);
  const { min, max } = peaks(wave, props.start, props.start + props.span, columns);
  const lineX = props.line === null ? -1 : x(props.line);
  for (let c = 0; c < columns; c++) {
    context.fillStyle = props.line !== null && c >= lineX ? '#8fd18b' : '#55575e';
    const top = middle - max[c] * (plot / 2 - 4);
    const bottom = middle - min[c] * (plot / 2 - 4);
    context.fillRect(c, top, 1, Math.max(1, bottom - top));
  }

  // Ruler
  const step = tickStep(props.span, width);
  const decimals = step < 0.01 ? 3 : step < 0.1 ? 2 : step < 1 ? 1 : 0;
  context.fillStyle = '#2a2c31';
  context.fillRect(0, plot, width, 1);
  context.font = '11px "IBM Plex Mono", monospace';
  context.textBaseline = 'top';
  for (let t = Math.ceil(props.start / step) * step; t <= props.start + props.span; t += step) {
    const tx = Math.round(x(t));
    context.fillStyle = '#4a4c52';
    context.fillRect(tx, plot, 1, 5);
    context.fillStyle = '#8a8c93';
    context.fillText(t.toFixed(decimals), tx + 3, plot + 6);
  }

  for (const other of props.others) {
    if (other < props.start || other > props.start + props.span) continue;
    context.fillStyle = 'rgba(230, 230, 227, 0.25)';
    context.fillRect(Math.round(x(other)), 0, 1, plot);
  }

  if (props.suggestion !== null) {
    const sx = Math.round(x(props.suggestion)) + 0.5;
    context.strokeStyle = '#5fb3f9';
    context.lineWidth = 1;
    context.setLineDash([4, 3]);
    context.beginPath();
    context.moveTo(sx, 0);
    context.lineTo(sx, plot);
    context.stroke();
    context.setLineDash([]);
    context.fillStyle = '#5fb3f9';
    context.fillText(`detected ${props.suggestion.toFixed(3)}`, sx + 4, 4);
  }

  if (props.playhead >= props.start && props.playhead <= props.start + props.span) {
    context.fillStyle = 'rgba(230, 230, 227, 0.8)';
    context.fillRect(Math.round(x(props.playhead)), 0, 1, plot);
  }

  if (props.line !== null) {
    const lx = Math.round(lineX);
    context.fillStyle = '#f2a93b';
    context.fillRect(lx - 1, 0, 2, plot);
    context.beginPath();
    context.roundRect(lx - 8, 0, 16, 12, 3);
    context.fill();
    context.font = '12px "IBM Plex Mono", monospace';
    context.textBaseline = 'bottom';
    const label = props.line.toFixed(3);
    const labelX = lx + 8 + context.measureText(label).width > width ? lx - 8 - context.measureText(label).width : lx + 8;
    context.fillText(label, labelX, plot - 6);
  }
}

watch(() => [props.wave, props.start, props.span, props.line, props.suggestion, props.playhead, props.others], draw, { deep: true });
let observer: ResizeObserver | null = null;
onMounted(() => { observer = new ResizeObserver(draw); observer.observe(canvas.value!); });
onBeforeUnmount(() => observer?.disconnect());

// ---------- mouse ----------

function timeAt(clientX: number) {
  const rect = canvas.value!.getBoundingClientRect();
  return props.start + (clientX - rect.left) / rect.width * props.span;
}

let dragging = false;

function onDown(event: PointerEvent) {
  if (!props.wave || event.button !== 0) return;
  dragging = true;
  canvas.value!.setPointerCapture(event.pointerId);
  canvas.value!.focus();
  emit('line', timeAt(event.clientX));
}

function onMove(event: PointerEvent) {
  if (dragging) emit('line', timeAt(event.clientX));
}

function onUp() {
  dragging = false;
}

function onWheel(event: WheelEvent) {
  if (!props.wave) return;
  event.preventDefault();
  if (event.shiftKey || Math.abs(event.deltaX) > Math.abs(event.deltaY)) {
    const delta = (event.shiftKey ? event.deltaY : event.deltaX) || event.deltaY;
    emit('view', props.start + delta / 600 * props.span, props.span);
    return;
  }
  // Zoom around the mouse: the time under it stays where it is.
  const anchor = timeAt(event.clientX);
  const span = Math.min(MAX_SPAN, Math.max(MIN_SPAN, props.span * Math.pow(1.0015, event.deltaY)));
  emit('view', anchor - (anchor - props.start) * span / props.span, span);
}
</script>

<template>
  <canvas ref="canvas" class="zoom" tabindex="0" @pointerdown="onDown" @pointermove="onMove" @pointerup="onUp"
    @pointercancel="onUp" @wheel="onWheel" />
</template>

<style scoped>
.zoom { display: block; width: 100%; height: 100%; cursor: text; outline: none; touch-action: none; }
.zoom:focus-visible { box-shadow: inset 0 0 0 1px var(--m-accent); }
</style>
