// The sound of the instrument recording, for drawing its waveform and finding where a note starts.

export interface Waveform {
  samples: Int16Array;
  rate: number;
  duration: number;
}

/** Shortest and longest part of the recording the zoom shows, in seconds. */
export const MIN_SPAN = 0.02;
export const MAX_SPAN = 8;

/** Same rate as GuiServer.WaveformSampleRate. */
const SAMPLE_RATE = 8000;

export async function loadWaveform(path: string): Promise<Waveform> {
  const response = await fetch(`/api/recording-audio?path=${encodeURIComponent(path)}`);
  if (!response.ok) {
    let message = `${response.status} ${response.statusText}`;
    try { message = (await response.json()).error || message; } catch { /* not JSON */ }
    throw new Error(message);
  }
  const buffer = await response.arrayBuffer();
  const samples = new Int16Array(buffer, 0, Math.floor(buffer.byteLength / 2));
  return { samples, rate: SAMPLE_RATE, duration: samples.length / SAMPLE_RATE };
}

/**
 * Highest and lowest level (-1..1) per column for the span start..end seconds. Columns past the end of the
 * recording are 0.
 */
export function peaks(wave: Waveform, start: number, end: number, columns: number) {
  const min = new Float32Array(columns);
  const max = new Float32Array(columns);
  const perColumn = (end - start) * wave.rate / columns;
  for (let c = 0; c < columns; c++) {
    const from = Math.max(0, Math.floor(start * wave.rate + c * perColumn));
    const to = Math.min(wave.samples.length, Math.max(from + 1, Math.floor(start * wave.rate + (c + 1) * perColumn)));
    let low = 0, high = 0;
    for (let i = from; i < to; i++) {
      const value = wave.samples[i];
      if (value < low) low = value;
      if (value > high) high = value;
    }
    min[c] = low / 32768;
    max[c] = high / 32768;
  }
  return { min, max };
}

/**
 * Where a note most likely starts near the given time: the place within ±radius seconds where the sound gets
 * louder most suddenly. Null if nothing stands out (silence or a steady sound).
 */
export function findNoteStart(wave: Waveform, around: number, radius = 0.15): number | null {
  const frame = Math.round(wave.rate * 0.002); // 2 ms
  const from = Math.max(0, Math.floor((around - radius) * wave.rate));
  const to = Math.min(wave.samples.length - frame, Math.floor((around + radius) * wave.rate));
  if (to - from < frame * 12) return null;

  const levels: number[] = [];
  for (let start = from; start + frame <= to; start += frame) {
    let sum = 0;
    for (let i = start; i < start + frame; i++) sum += wave.samples[i] * wave.samples[i];
    levels.push(Math.sqrt(sum / frame) / 32768);
  }

  const before = 10, after = 3;
  let best = -1, bestScore = 0;
  for (let i = before; i < levels.length - after; i++) {
    let quiet = 0, loud = 0;
    for (let k = i - before; k < i; k++) quiet += levels[k];
    for (let k = i; k < i + after; k++) loud += levels[k];
    quiet /= before;
    loud /= after;
    const score = (loud - quiet) / (quiet + 0.003);
    if (loud > quiet * 2.5 && score > bestScore) { bestScore = score; best = i; }
  }
  if (best < 0) return null;

  // The start is the first sample of that frame that rises clearly above the quiet part before it.
  let quiet = 0;
  for (let k = best - before; k < best; k++) quiet += levels[k];
  const threshold = Math.max(quiet / before * 2, 0.002) * 32768;
  const frameStart = from + best * frame;
  for (let i = Math.max(from, frameStart - frame); i < frameStart + frame * after; i++) {
    if (Math.abs(wave.samples[i]) > threshold) return i / wave.rate;
  }
  return frameStart / wave.rate;
}
