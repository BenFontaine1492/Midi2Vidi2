export const NOTE_NAMES = ['C', 'C#', 'D', 'D#', 'E', 'F', 'F#', 'G', 'G#', 'A', 'A#', 'B'];

/** MIDI 60 = C4, like the server. */
export const noteName = (pitch: number) => `${NOTE_NAMES[((pitch % 12) + 12) % 12]}${Math.floor(pitch / 12) - 1}`;

/** 1:05.3 */
export function formatTime(seconds: number) {
  const tenths = Math.round(Math.max(0, seconds) * 10);
  const minutes = Math.floor(tenths / 600);
  return `${minutes}:${((tenths % 600) / 10).toFixed(1).padStart(4, '0')}`;
}

/** 1:05 */
export const formatShortTime = (seconds: number) => formatTime(seconds).replace(/\.\d$/, '');

export function formatMilliseconds(ms: number) {
  return ms >= 1000 ? `${(ms / 1000).toFixed(2)} s` : `${Math.round(ms)} ms`;
}

const NATURAL_PITCH_CLASSES: Record<string, number> = { C: 0, D: 2, E: 4, F: 5, G: 7, A: 9, B: 11 };

export interface Exclusion { pitchClass: number; octave: number | null }

/** "G3, F#, Bb2" -> exclusions, or null if a note name is invalid. Same rules as the server. */
export function parseExclusions(text: string | undefined): Exclusion[] | null {
  const result: Exclusion[] = [];
  for (const token of (text || '').split(/[,; ]+/).filter(Boolean)) {
    const match = /^([A-Ga-g])(#|b)?(-?\d+)?$/.exec(token);
    if (!match) return null;
    let pitchClass = NATURAL_PITCH_CLASSES[match[1].toUpperCase()];
    if (match[2] === '#') pitchClass = (pitchClass + 1) % 12;
    if (match[2] === 'b') pitchClass = (pitchClass + 11) % 12;
    result.push({ pitchClass, octave: match[3] === undefined ? null : Number(match[3]) });
  }
  return result;
}

export const isExcluded = (pitch: number, exclusions: Exclusion[]) =>
  exclusions.some(e => pitch % 12 === e.pitchClass && (e.octave === null || Math.floor(pitch / 12) - 1 === e.octave));

/** Track colors: one per track, told apart by lightness as well as hue. */
export const TRACK_COLORS = ['#f2a93b', '#5fb3f9', '#e86f5c', '#8fd18b', '#d9d36a', '#c39bf0', '#4fd1c5', '#f28dc2'];
export const trackColor = (index: number) => TRACK_COLORS[index % TRACK_COLORS.length];
