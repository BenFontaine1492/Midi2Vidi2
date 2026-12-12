<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted } from 'vue';
import AppHeader from './components/AppHeader.vue';
import ArrangePage from './pages/ArrangePage.vue';
import MixerPage from './pages/MixerPage.vue';
import OutputPage from './pages/OutputPage.vue';
import RecordingPage from './pages/RecordingPage.vue';
import SoundPage from './pages/SoundPage.vue';
import VideoPage from './pages/VideoPage.vue';
import { song, start, state } from './store';

onMounted(start);

/**
 * The pages are laid out for a window of at least 1400 × 720 CSS pixels. A smaller window (or a high display scaling)
 * shrinks the whole app evenly, like the browser's zoom, instead of cramping it; it is never scaled up.
 */
const DESIGN_WIDTH = 1400;
const DESIGN_HEIGHT = 720;

function fitToWindow() {
  const fit = Math.min(window.innerWidth / DESIGN_WIDTH, window.innerHeight / DESIGN_HEIGHT);
  const scale = Math.round(Math.min(1, Math.max(0.7, fit)) * 1000) / 1000;
  const root = document.documentElement;
  root.style.zoom = scale === 1 ? '' : String(scale);
  root.style.setProperty('--app-zoom', String(scale));
}
fitToWindow();
window.addEventListener('resize', fitToWindow);
onBeforeUnmount(() => window.removeEventListener('resize', fitToWindow));

const PAGES = {
  arrange: ArrangePage, mixer: MixerPage, sound: SoundPage, video: VideoPage, recording: RecordingPage, output: OutputPage,
};
/** Recording and Output also work without a song; the other pages need one. */
const needsSong = computed(() => !['recording', 'output'].includes(state.page));

const noticeOpen = computed({
  get: () => !!state.notice,
  set: open => { if (!open) state.notice = ''; },
});

function answer(ok: boolean) {
  state.confirm?.resolve(ok);
  state.confirm = null;
}
</script>

<template>
  <v-app>
    <AppHeader />
    <main class="main">
      <component :is="PAGES[state.page]" v-if="state.settings && (song || !needsSong)" />
      <div v-else-if="!state.loading" class="empty muted">
        {{ state.songError ? 'The MIDI file could not be read.' : state.files.length ? 'Choose a MIDI file.' : 'Add a MIDI file to begin.' }}
      </div>
    </main>

    <v-dialog :model-value="!!state.confirm" max-width="440" persistent>
      <v-card class="pa-2">
        <v-card-text>{{ state.confirm?.message }}</v-card-text>
        <v-card-actions>
          <v-spacer />
          <v-btn variant="text" @click="answer(false)">Cancel</v-btn>
          <v-btn color="primary" variant="flat" @click="answer(true)">OK</v-btn>
        </v-card-actions>
      </v-card>
    </v-dialog>

    <v-snackbar v-model="noticeOpen" :timeout="7000" location="bottom">
      {{ state.notice }}
      <template #actions>
        <v-btn variant="text" @click="state.notice = ''">Close</v-btn>
      </template>
    </v-snackbar>
  </v-app>
</template>

<style scoped>
:deep(.v-application__wrap) { height: calc(100vh / var(--app-zoom, 1)); min-height: 0; display: flex; flex-direction: column; }
.main { background: var(--m-bg); flex: 1; min-height: 0; overflow: hidden; }
.main > * { height: 100%; }
.empty { padding: 48px 24px; text-align: center; }
</style>
