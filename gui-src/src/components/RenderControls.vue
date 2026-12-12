<script setup lang="ts">
// Preview / Render / Cancel buttons, the auto-preview switch and the progress of the running render.
import { mdiMovieOpenOutline, mdiPlay, mdiStop } from '@mdi/js';
import { useRenderStatus } from '../lib/renderStatus';
import { cancelRender, previewSeconds, previewWindowText, song, startRender, state } from '../store';

defineProps<{ compact?: boolean; vertical?: boolean }>();

const { running, fraction, statusText, statusClass } = useRenderStatus();
</script>

<template>
  <div v-if="vertical" class="controls vertical">
    <v-btn color="primary" variant="flat" size="large" block :prepend-icon="mdiPlay" :disabled="!song" @click="startRender(true)">
      Preview {{ previewSeconds }} s
    </v-btn>
    <v-btn size="large" block :prepend-icon="mdiMovieOpenOutline"
      :disabled="!song || (running && state.status?.mode === 'full')" @click="startRender(false)">Render full video</v-btn>
    <v-checkbox v-model="state.autoPreview" label="Auto-preview after changes" />
    <div class="foot">
      <v-progress-linear v-if="running" :model-value="fraction * 100" height="4" class="mb-2" />
      <div class="d-flex align-start ga-2">
        <span class="status flex-grow-1" :class="statusClass" :title="statusText">
          {{ statusText || `Preview window ${previewWindowText}` }}
        </span>
        <a v-if="running" href="#" class="bad" @click.prevent="cancelRender">Cancel</a>
        <a v-else href="#" @click.prevent="state.page = 'output'">Log</a>
      </div>
    </div>
  </div>
  <div v-else class="controls" :class="{ compact }">
    <div class="d-flex align-center ga-2 flex-wrap">
      <v-btn color="primary" variant="flat" :prepend-icon="mdiPlay" :disabled="!song" @click="startRender(true)">
        Preview {{ previewSeconds }} s
      </v-btn>
      <v-btn :prepend-icon="mdiMovieOpenOutline" :disabled="!song || (running && state.status?.mode === 'full')"
        @click="startRender(false)">Render full video</v-btn>
      <v-btn v-if="running" :prepend-icon="mdiStop" variant="text" color="error" @click="cancelRender">Cancel</v-btn>
      <v-spacer />
      <v-checkbox v-model="state.autoPreview" label="Auto-preview after changes" class="flex-grow-0" />
    </div>
    <v-progress-linear v-if="running" :model-value="fraction * 100" height="4" class="mt-2" />
    <div class="status text-truncate mt-1" :class="statusClass" :title="statusText">
      {{ statusText || (compact ? '' : `Preview window ${previewWindowText}`) }}&nbsp;
    </div>
  </div>
</template>

<style scoped>
.status { font-size: 12px; min-height: 18px; }
.vertical { display: flex; flex-direction: column; gap: 10px; height: 100%; }
/* Vuetify lets block buttons grow; in a column that would make them tall. */
.vertical > .v-btn { flex: none; }
.vertical .foot { margin-top: auto; border-top: 1px solid var(--m-line); padding-top: 10px; font-size: 12px; }
.vertical .status { line-height: 1.4; }
.vertical a { color: var(--m-accent); }
.vertical a.bad { color: var(--m-bad); }
</style>
