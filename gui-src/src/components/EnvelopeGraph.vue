<script setup lang="ts">
// The volume shape of one note: attack, decay, a held part, then the release after the note ends.
import { onBeforeUnmount, onMounted, ref, watch } from 'vue';
import type { Envelope } from '../lib/instruments';

const props = defineProps<{ envelope: Envelope; color: string }>();
const canvas = ref<HTMLCanvasElement>();

function draw() {
  const view = canvas.value;
  if (!view) return;
  const ratio = window.devicePixelRatio || 1;
  const width = view.clientWidth, height = view.clientHeight;
  if (!width) return;
  view.width = width * ratio;
  view.height = height * ratio;
  const context = view.getContext('2d')!;
  context.setTransform(ratio, 0, 0, ratio, 0, 0);
  context.clearRect(0, 0, width, height);

  const e = props.envelope;
  const attack = Math.max(e.attack, 5), decay = e.decay, release = Math.max(e.release, 5);
  const sustain = e.sustain / 100;
  const hold = Math.max(300, (attack + decay) * 0.5);
  const noteEnd = attack + decay + hold;
  const total = noteEnd + release;
  const pad = 8, plotHeight = height - 2 * pad - 14;
  const x = (ms: number) => pad + ms / total * (width - 2 * pad);
  const y = (level: number) => pad + (1 - level) * plotHeight;

  context.fillStyle = 'rgba(255, 255, 255, 0.04)';
  context.fillRect(x(0), pad, x(noteEnd) - x(0), plotHeight);
  context.fillStyle = '#6f7178';
  context.font = '11px "IBM Plex Sans", sans-serif';
  context.textBaseline = 'top';
  context.fillText('note played', x(0) + 4, pad + plotHeight + 3);
  // Without a release there is no room after the note: the label then ends at the right edge.
  const releaseX = Math.min(x(noteEnd) + 4, width - pad - context.measureText('release').width);
  context.fillText('release', releaseX, pad + plotHeight + 3);
  context.fillRect(x(noteEnd), pad, 1, plotHeight);

  context.beginPath();
  context.moveTo(x(0), y(0));
  context.lineTo(x(attack), y(1));
  context.lineTo(x(attack + decay), y(sustain));
  context.lineTo(x(noteEnd), y(sustain));
  context.lineTo(x(total), y(0));
  context.strokeStyle = props.color;
  context.lineWidth = 2;
  context.stroke();
}

watch(() => [props.envelope.attack, props.envelope.decay, props.envelope.sustain, props.envelope.release, props.color], draw);
let observer: ResizeObserver | null = null;
onMounted(() => {
  observer = new ResizeObserver(draw);
  observer.observe(canvas.value!);
});
onBeforeUnmount(() => observer?.disconnect());
</script>

<template>
  <canvas ref="canvas" class="envelope" />
</template>

<style scoped>
.envelope { display: block; width: 100%; height: 110px; background: var(--m-field); border-radius: 3px; }
</style>
