<script setup lang="ts">
// The whole recording: its sound, a tick per note start and the part shown in the zoom below.
import { onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { type Waveform, peaks } from '../lib/waveform';
import type { RowStatus } from '../lib/timestamps';

const props = defineProps<{
  wave: Waveform | null;
  markers: { time: number | null; status: RowStatus }[];
  selected: number;
  viewStart: number;
  viewSpan: number;
}>();
const emit = defineEmits<{ pick: [time: number] }>();

const canvas = ref<HTMLCanvasElement>();
let cache: { key: string; min: Float32Array; max: Float32Array } | null = null;

const MARK_COLORS: Record<RowStatus, string> = { ok: '#6f7178', check: '#f2a93b', missing: '#ff8a73', error: '#ff8a73' };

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

  const columns = Math.floor(width);
  const key = `${wave.samples.length}|${columns}`;
  if (cache?.key !== key) cache = { key, ...peaks(wave, 0, wave.duration, columns) };
  const middle = height / 2;
  context.fillStyle = '#4f6b4d';
  for (let c = 0; c < columns; c++) {
    const level = Math.max(-cache.min[c], cache.max[c]);
    const h = Math.max(1, level * (height - 4));
    context.fillRect(c, middle - h / 2, 1, h);
  }

  const x = (time: number) => time / wave.duration * width;
  props.markers.forEach((marker, index) => {
    if (marker.time === null) return;
    const selected = index === props.selected;
    context.fillStyle = selected ? '#f2a93b' : MARK_COLORS[marker.status];
    context.fillRect(Math.round(x(marker.time)), selected ? 0 : height - 10, selected ? 2 : 1, selected ? height : 10);
  });

  const left = x(props.viewStart), right = x(props.viewStart + props.viewSpan);
  context.fillStyle = 'rgba(242, 169, 59, 0.10)';
  context.fillRect(left, 0, Math.max(3, right - left), height);
  context.strokeStyle = '#f2a93b';
  context.lineWidth = 1.5;
  context.strokeRect(left + 0.75, 0.75, Math.max(3, right - left) - 1.5, height - 1.5);
}

watch(() => [props.wave, props.markers, props.selected, props.viewStart, props.viewSpan], draw, { deep: true });
let observer: ResizeObserver | null = null;
onMounted(() => { observer = new ResizeObserver(draw); observer.observe(canvas.value!); });
onBeforeUnmount(() => observer?.disconnect());

function onClick(event: MouseEvent) {
  if (!props.wave) return;
  const rect = canvas.value!.getBoundingClientRect();
  emit('pick', (event.clientX - rect.left) / rect.width * props.wave.duration);
}
</script>

<template>
  <canvas ref="canvas" class="overview" @click="onClick" />
</template>

<style scoped>
.overview { display: block; width: 100%; height: 56px; cursor: pointer; }
</style>
