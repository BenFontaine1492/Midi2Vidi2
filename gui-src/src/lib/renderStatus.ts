// The one-line status of the running or last render, shared by the preview controls of every page.
import { computed, onBeforeUnmount, onMounted, ref } from 'vue';
import { estimateSecondsLeft, failureText, state } from '../store';

export function useRenderStatus() {
  const running = computed(() => state.status?.state === 'running');
  const fraction = computed(() => state.status?.progress?.fraction ?? 0);

  // Re-evaluates the time-left estimate once a second.
  const tick = ref(0);
  let timer: number | undefined;
  onMounted(() => { timer = window.setInterval(() => tick.value++, 1000); });
  onBeforeUnmount(() => clearInterval(timer));

  const statusText = computed(() => {
    void tick.value;
    const status = state.status;
    if (!status) return '';
    if (status.state === 'running') {
      const what = status.mode === 'preview' ? 'Preview' : 'Full video';
      const left = estimateSecondsLeft();
      const leftText = left === null ? '' : left < 60 ? ` · about ${Math.max(1, Math.round(left))} s left` : ` · about ${Math.round(left / 60)} min left`;
      return `${what}: ${status.progress?.stage || 'starting'} · ${Math.round(fraction.value * 100)} %${leftText}`;
    }
    if (state.autoMessage) return state.autoMessage;
    if (status.state === 'failed') return failureText.value;
    if (status.state === 'cancelled') return 'Cancelled';
    if (state.result) return state.result.text;
    return '';
  });

  const statusClass = computed(() =>
    state.status?.state === 'failed' || (state.autoMessage && state.status?.state !== 'running') ? 'bad' : 'muted');

  return { running, fraction, statusText, statusClass };
}
