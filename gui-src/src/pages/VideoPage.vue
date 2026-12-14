<script setup lang="ts">
// Settings for the picture: size of the split screen and the preview, pauses, BadApplify.
import { computed, ref } from 'vue';
import { mdiUpload } from '@mdi/js';
import PreviewPanel from '../components/PreviewPanel.vue';
import SettingRow from '../components/SettingRow.vue';
import { uploadWithProgress } from '../lib/api';
import { videoLayout } from '../lib/layout';
import { loadVideoList, settings, shownTracks, state, trackRecording } from '../store';

const s = computed(() => settings());

const SPLIT_SIZES = [
  { title: 'up to 720p', value: '720' }, { title: 'up to 1080p', value: '1080' }, { title: 'up to 1440p', value: '1440' },
  { title: 'up to 4K', value: '2160' }, { title: 'no limit', value: '0' },
];
const PREVIEW_SIZES = [
  { title: '144p', value: '144' }, { title: '240p', value: '240' }, { title: '360p', value: '360' },
  { title: '480p', value: '480' }, { title: '720p', value: '720' }, { title: 'full size', value: '0' },
];

// Size of the recording that sets the tile size (the first shown track's), read from the video file itself.
const source = ref<{ width: number; height: number } | null>(null);
const recordingUrl = computed(() => {
  const lead = shownTracks.value[0] ? trackRecording(shownTracks.value[0]).recording : state.recordings[0];
  const path = (lead?.videoPath || '').trim();
  return path ? `/api/recording?path=${encodeURIComponent(path)}` : '';
});
function onMetadata(event: Event) {
  const video = event.target as HTMLVideoElement;
  source.value = video.videoWidth ? { width: video.videoWidth, height: video.videoHeight } : null;
  video.removeAttribute('src'); // only the size was needed
  video.load();
}

const layouts = computed(() => {
  if (!source.value) return null;
  const count = Math.max(1, shownTracks.value.length);
  const split = Number(s.value.maxSplitScreenHeight);
  const preview = Number(s.value.previewHeight);
  return {
    count,
    full: videoLayout(count, source.value.width, source.value.height, split, null),
    preview: videoLayout(count, source.value.width, source.value.height, split, preview > 0 ? preview : null),
  };
});

const silhouetteStatus = ref('');
const uploading = ref(false);
const fileInput = ref<HTMLInputElement>();

async function uploadSilhouette() {
  const file = fileInput.value?.files?.[0];
  if (fileInput.value) fileInput.value.value = '';
  if (!file) return;
  uploading.value = true;
  try {
    const result = await uploadWithProgress<{ path: string; durationSeconds: number }>(
      `/api/upload-video?name=${encodeURIComponent(file.name)}`, file,
      fraction => { silhouetteStatus.value = `Uploading ${file.name}… ${Math.round(fraction * 100)} %`; });
    silhouetteStatus.value = `Uploaded to ${result.path} (${result.durationSeconds.toFixed(1)} s)`;
    s.value.badAppleVideoPath = result.path;
    s.value.badApplify = true;
    loadVideoList();
  } catch (error) {
    silhouetteStatus.value = (error as Error).message;
  } finally {
    uploading.value = false;
  }
}
</script>

<template>
  <div class="page">
    <section class="form">
      <div class="section-title mb-1">Video</div>
      <SettingRow label="Split-screen size"
        help="With several shown tracks, the whole split-screen video must fit into this 16:9 size; the tiles are scaled down. Larger sizes take much longer to render. A single track is never scaled.">
        <v-select v-model="s.maxSplitScreenHeight" :items="SPLIT_SIZES" style="max-width: 200px" />
      </SettingRow>
      <SettingRow label="Preview resolution"
        help="Previews are rendered this small, so they are fast. The full video is not affected. Full size: the preview looks exactly like the full video.">
        <v-select v-model="s.previewHeight" :items="PREVIEW_SIZES" style="max-width: 200px" />
      </SettingRow>
      <SettingRow label="Preview length" help="How many seconds a preview renders. Choose where it starts on the timeline of the Arrange page.">
        <v-text-field v-model.number="s.previewLength" type="number" min="1" max="600" suffix="s" style="max-width: 200px" />
      </SettingRow>
      <SettingRow label="Resulting size">
        <div v-if="layouts" class="sizes mono">
          <span class="muted">Full video</span>
          <span>{{ layouts.full.width }} × {{ layouts.full.height }}</span>
          <span class="muted">Preview</span>
          <span>{{ layouts.preview.width }} × {{ layouts.preview.height }}</span>
        </div>
        <div v-else class="muted">Unknown until the instrument recording is set up.</div>
        <template v-if="layouts" #help>
          {{ layouts.count }} shown {{ layouts.count === 1 ? 'track' : 'tracks' }}
          <template v-if="layouts.count > 1"> in {{ layouts.full.columns }} × {{ layouts.full.rows }} tiles of
            {{ layouts.full.tileWidth }} × {{ layouts.full.tileHeight }}</template>.
          Tracks set to “sound only” and drum tracks get no tile.
        </template>
      </SettingRow>
      <SettingRow label="Keep picture during pauses"
        help="Between two notes, keep showing the last picture until the next note starts, instead of a black screen. Stops flickering when notes have very short pauses. The sound is not changed.">
        <v-switch v-model="s.holdLastFrame" :label="s.holdLastFrame ? 'On' : 'Off'" />
      </SettingRow>
      <SettingRow label="BadApplify"
        help="Lays a black-and-white silhouette video (like “Bad Apple!!”) over the video and inverts the colours wherever the silhouette is black. The sound is not changed.">
        <v-switch v-model="s.badApplify" :label="s.badApplify ? 'On' : 'Off'" />
      </SettingRow>
      <SettingRow label="Silhouette video"
        help="A black-and-white video, e.g. the “Bad Apple!!” shadow-art video. It is not included: upload your own. It is stretched to the size of the video and loops if it is shorter than the song.">
        <div class="d-flex ga-2 align-center">
          <v-combobox v-model="s.badAppleVideoPath" :items="state.videos" style="max-width: 360px" />
          <v-btn height="40" :prepend-icon="mdiUpload" :loading="uploading" @click="fileInput?.click()">Upload</v-btn>
          <input ref="fileInput" type="file" accept="video/*" hidden @change="uploadSilhouette">
        </div>
        <div v-if="silhouetteStatus" class="muted mt-1 status">{{ silhouetteStatus }}</div>
      </SettingRow>
    </section>
    <aside class="side panel-border-left">
      <PreviewPanel class="pa-4" />
    </aside>
    <video v-if="recordingUrl" :key="recordingUrl" :src="recordingUrl" preload="metadata" muted hidden
      @loadedmetadata="onMetadata" />
  </div>
</template>

<style scoped>
.page { display: grid; grid-template-columns: minmax(0, 1fr) clamp(400px, 30vw, 760px); grid-template-rows: minmax(0, 1fr); min-height: 0; }
.page { overflow: hidden; }
/* Two columns of settings on wide screens, one on narrow ones; anything more scrolls down, never sideways. */
.form {
  padding: 20px 28px; overflow-x: hidden; overflow-y: auto; display: grid; align-content: start;
  grid-template-columns: repeat(auto-fill, minmax(min(100%, 520px), 1fr)); column-gap: 48px;
}
.form > .section-title, .form > :last-child:not(.setting) { grid-column: 1 / -1; }
.side { background: var(--m-panel); overflow: auto; }
.sizes { display: grid; grid-template-columns: 90px auto; gap: 4px 12px; font-size: 13px; padding-top: 8px; }
.status { font-size: 12px; }
</style>
