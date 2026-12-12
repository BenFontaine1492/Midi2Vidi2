<script setup lang="ts">
// Tracks on the left, preview and timeline in the middle, the selected track's settings on the right.
import PreviewPanel from '../components/PreviewPanel.vue';
import Timeline from '../components/Timeline.vue';
import TrackInspector from '../components/TrackInspector.vue';
import TrackList from '../components/TrackList.vue';
</script>

<template>
  <div class="arrange">
    <aside class="tracks" aria-label="Tracks">
      <TrackList />
    </aside>
    <main class="center">
      <PreviewPanel side />
      <Timeline />
    </main>
    <aside class="settings" aria-label="Track settings">
      <TrackInspector />
    </aside>
  </div>
</template>

<style scoped>
.arrange { display: flex; min-height: 0; overflow: hidden; }
.tracks { flex: 0 1 clamp(280px, 18vw, 420px); min-width: 260px; border-right: 1px solid var(--m-line); overflow-y: auto; }
.center { flex: 1 1 560px; min-width: 0; min-height: 0; display: flex; flex-direction: column; gap: 12px; padding: 16px; overflow: hidden; }
.center > :first-child { flex: 1 1 0; }
.center > :last-child { flex: none; }
.settings { flex: 0 0 clamp(320px, 20vw, 460px); border-left: 1px solid var(--m-line); padding: 16px; overflow-y: auto; box-sizing: border-box; }
</style>
