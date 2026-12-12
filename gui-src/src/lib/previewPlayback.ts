// Keeps the preview playing where it was when the page changes: every page has its own player, so the position
// and play state of the shown video are remembered here and taken over by the next player.
import { onBeforeUnmount, watch, type Ref } from 'vue';

const saved = { url: '', time: 0, playing: false };

/** autoplay: start a newly rendered video by itself (only the first time it is shown). */
export function usePreviewPlayback(player: Ref<HTMLVideoElement | undefined>, autoplay: boolean) {
  let leaving = false;

  const remember = (video: HTMLVideoElement) => {
    if (leaving) return;
    saved.url = video.getAttribute('src') ?? '';
    saved.time = video.currentTime;
    saved.playing = !video.paused && !video.ended;
  };

  function attach(video: HTMLVideoElement) {
    const url = video.getAttribute('src') ?? '';
    const resume = () => {
      if (saved.url === url) {
        if (saved.time > 0 && saved.time < video.duration) video.currentTime = saved.time;
        if (saved.playing) video.play().catch(() => { });
      } else {
        saved.url = url;
        saved.time = 0;
        saved.playing = autoplay;
        if (autoplay) video.play().catch(() => { });
      }
    };
    if (video.readyState >= 1) resume(); else video.addEventListener('loadedmetadata', resume, { once: true });
    for (const name of ['play', 'pause', 'ended', 'seeked', 'timeupdate']) {
      video.addEventListener(name, () => remember(video));
    }
  }

  watch(player, video => { if (video) attach(video); }, { immediate: true, flush: 'post' });

  // Removing a playing video from the page pauses it: note its state before that happens.
  onBeforeUnmount(() => {
    if (player.value) remember(player.value);
    leaving = true;
  });
}
