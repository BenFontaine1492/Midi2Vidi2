import { noteName } from './music';

export interface Envelope { attack: number; decay: number; sustain: number; release: number } // ms, ms, %, ms

export const ENVELOPE_OFF: Envelope = { attack: 0, decay: 0, sustain: 100, release: 0 };

/** Envelopes per instrument family, used by "Automatic note shaping". */
export const ENVELOPE_PRESETS: Record<string, Envelope> = {
  bowed:    { attack: 40, decay: 0,   sustain: 100, release: 250 },
  woodwind: { attack: 20, decay: 0,   sustain: 100, release: 150 },
  brass:    { attack: 30, decay: 0,   sustain: 100, release: 200 },
  voice:    { attack: 60, decay: 0,   sustain: 100, release: 300 },
  plucked:  { attack: 0,  decay: 600, sustain: 50,  release: 400 },
  piano:    { attack: 0,  decay: 800, sustain: 60,  release: 300 },
  mallet:   { attack: 0,  decay: 400, sustain: 40,  release: 500 },
  organ:    { attack: 10, decay: 0,   sustain: 100, release: 100 },
  timpani:  { attack: 0,  decay: 0,   sustain: 100, release: 500 },
};

export const isEnvelopeOff = (e: Envelope) => e.attack <= 5 && e.release <= 5 && (e.sustain >= 100 || e.decay <= 0);

export type Family = 'Woodwinds' | 'Brass' | 'Percussion' | 'Keys' | 'Guitars' | 'Strings' | 'Voices' | 'Other';
export const FAMILY_ORDER: Family[] = ['Woodwinds', 'Brass', 'Percussion', 'Keys', 'Guitars', 'Strings', 'Voices', 'Other'];

export interface InstrumentPreset {
  keys: string[];
  volume: number | null; // null = unpitched percussion: left alone
  envelope: string | null;
  family: Family;
}

/**
 * Instruments recognised in track names. A keyword matches whole words of the name (case ignored); keywords of
 * 3+ letters also match the start of a word ("horn" -> "Horns", "tromb" -> "Trombones"). When several match, the
 * longest keyword wins, so "Bass Clarinet" is a bass clarinet, not a clarinet or a bass.
 */
export const INSTRUMENT_PRESETS: InstrumentPreset[] = [
  { keys: ['violin', 'vln', 'vl', 'geige', 'violine'], volume: 1.0, envelope: 'bowed', family: 'Strings' },
  { keys: ['viola', 'vla', 'bratsche'], volume: 0.8, envelope: 'bowed', family: 'Strings' },
  { keys: ['cello', 'celli', 'vc', 'violoncello'], volume: 0.6, envelope: 'bowed', family: 'Strings' },
  { keys: ['contrabass', 'double bass', 'kontrabass', 'cb'], volume: 0.5, envelope: 'bowed', family: 'Strings' },
  { keys: ['bass'], volume: 0.5, envelope: 'bowed', family: 'Strings' },
  { keys: ['strings', 'string ensemble', 'streicher'], volume: 0.8, envelope: 'bowed', family: 'Strings' },
  { keys: ['pizzicato', 'pizz'], volume: 0.9, envelope: 'plucked', family: 'Strings' },
  { keys: ['guitar', 'gitarre', 'gtr'], volume: 0.9, envelope: 'plucked', family: 'Guitars' },
  { keys: ['acoustic bass', 'electric bass', 'fretless bass', 'slap bass', 'bass guitar', 'e bass'], volume: 0.5, envelope: 'plucked', family: 'Guitars' },
  { keys: ['piccolo', 'picc'], volume: 0.8, envelope: 'woodwind', family: 'Woodwinds' },
  { keys: ['flute', 'fl', 'flöte', 'querflöte', 'flauto'], volume: 1.0, envelope: 'woodwind', family: 'Woodwinds' },
  { keys: ['recorder', 'blockflöte'], volume: 1.0, envelope: 'woodwind', family: 'Woodwinds' },
  { keys: ['oboe', 'ob'], volume: 0.9, envelope: 'woodwind', family: 'Woodwinds' },
  { keys: ['english horn', 'cor anglais', 'englischhorn'], volume: 0.8, envelope: 'woodwind', family: 'Woodwinds' },
  { keys: ['clarinet', 'clar', 'cl', 'klarinette'], volume: 0.9, envelope: 'woodwind', family: 'Woodwinds' },
  { keys: ['bass clarinet', 'bass clar', 'bass cl', 'bassklarinette'], volume: 0.6, envelope: 'woodwind', family: 'Woodwinds' },
  { keys: ['bassoon', 'bsn', 'fagott'], volume: 0.6, envelope: 'woodwind', family: 'Woodwinds' },
  { keys: ['contrabassoon', 'contra bassoon', 'kontrafagott'], volume: 0.5, envelope: 'woodwind', family: 'Woodwinds' },
  { keys: ['sax'], volume: 0.8, envelope: 'woodwind', family: 'Woodwinds' },
  { keys: ['soprano sax', 'alto sax'], volume: 0.9, envelope: 'woodwind', family: 'Woodwinds' },
  { keys: ['tenor sax'], volume: 0.8, envelope: 'woodwind', family: 'Woodwinds' },
  { keys: ['baritone sax', 'bariton sax', 'bari sax'], volume: 0.6, envelope: 'woodwind', family: 'Woodwinds' },
  { keys: ['trumpet', 'tpt', 'trp', 'trompete', 'tromba'], volume: 0.9, envelope: 'brass', family: 'Brass' },
  { keys: ['horn', 'hn', 'french horn', 'corno'], volume: 0.8, envelope: 'brass', family: 'Brass' },
  { keys: ['trombone', 'tromb', 'tbn', 'posaune'], volume: 0.7, envelope: 'brass', family: 'Brass' },
  { keys: ['bass trombone', 'bass tromb', 'bassposaune'], volume: 0.6, envelope: 'brass', family: 'Brass' },
  { keys: ['tuba', 'tba', 'cimbasso'], volume: 0.5, envelope: 'brass', family: 'Brass' },
  { keys: ['brass', 'blechbläser'], volume: 0.8, envelope: 'brass', family: 'Brass' },
  { keys: ['harp', 'harfe'], volume: 1.0, envelope: 'plucked', family: 'Keys' },
  { keys: ['celesta', 'glock', 'xylo', 'vibraphone', 'marimba', 'bells', 'chimes'], volume: 0.9, envelope: 'mallet', family: 'Percussion' },
  { keys: ['piano', 'pno', 'klavier'], volume: 0.8, envelope: 'piano', family: 'Keys' },
  { keys: ['organ', 'orgel'], volume: 0.7, envelope: 'organ', family: 'Keys' },
  { keys: ['timpani', 'timp', 'pauke'], volume: 0.6, envelope: 'timpani', family: 'Percussion' },
  { keys: ['choir', 'chor', 'soprano', 'sopran'], volume: 1.0, envelope: 'voice', family: 'Voices' },
  { keys: ['voice', 'vocals', 'vox', 'stimme'], volume: 1.0, envelope: 'voice', family: 'Voices' },
  { keys: ['alto', 'alt'], volume: 0.9, envelope: 'voice', family: 'Voices' },
  { keys: ['tenor'], volume: 0.8, envelope: 'voice', family: 'Voices' },
  { keys: ['baritone', 'bariton'], volume: 0.6, envelope: 'voice', family: 'Voices' },
  { keys: ['drum', 'bass drum', 'snare', 'cymbal', 'crash', 'triangle', 'gong', 'tam tam', 'tamtam', 'perc',
    'tambourine', 'woodblock', 'hihat', 'hi hat'], volume: null, envelope: null, family: 'Percussion' },
];

const keywordWordMatches = (word: string, keyword: string) => word === keyword || (keyword.length >= 3 && word.startsWith(keyword));

export interface InstrumentMatch extends InstrumentPreset { key: string }

/** The instrument recognised in a name (percussion included), or null. */
export function instrumentMatch(name: string): InstrumentMatch | null {
  const words = name.toLowerCase().split(/[^a-zäöüß]+/).filter(Boolean);
  let best: InstrumentMatch | null = null;
  let bestLength = 0;
  for (const preset of INSTRUMENT_PRESETS) {
    for (const key of preset.keys) {
      if (key.length <= bestLength) continue;
      const keyWords = key.split(' ');
      const found = words.some((_, start) =>
        keyWords.every((keyWord, offset) => words[start + offset] !== undefined && keywordWordMatches(words[start + offset], keyWord)));
      if (found) {
        best = { ...preset, key };
        bestLength = key.length;
      }
    }
  }
  return best;
}

/** General MIDI instrument names, by program number (0..127). */
export const GM_INSTRUMENTS = [
  'Acoustic Grand Piano', 'Bright Acoustic Piano', 'Electric Grand Piano', 'Honky-tonk Piano', 'Electric Piano 1',
  'Electric Piano 2', 'Harpsichord', 'Clavinet', 'Celesta', 'Glockenspiel', 'Music Box', 'Vibraphone', 'Marimba',
  'Xylophone', 'Tubular Bells', 'Dulcimer', 'Drawbar Organ', 'Percussive Organ', 'Rock Organ', 'Church Organ',
  'Reed Organ', 'Accordion', 'Harmonica', 'Tango Accordion', 'Acoustic Guitar (nylon)', 'Acoustic Guitar (steel)',
  'Electric Guitar (jazz)', 'Electric Guitar (clean)', 'Electric Guitar (muted)', 'Overdriven Guitar',
  'Distortion Guitar', 'Guitar Harmonics', 'Acoustic Bass', 'Electric Bass (finger)', 'Electric Bass (pick)',
  'Fretless Bass', 'Slap Bass 1', 'Slap Bass 2', 'Synth Bass 1', 'Synth Bass 2', 'Violin', 'Viola', 'Cello',
  'Contrabass', 'Tremolo Strings', 'Pizzicato Strings', 'Orchestral Harp', 'Timpani', 'String Ensemble 1',
  'String Ensemble 2', 'Synth Strings 1', 'Synth Strings 2', 'Choir Aahs', 'Voice Oohs', 'Synth Voice',
  'Orchestra Hit', 'Trumpet', 'Trombone', 'Tuba', 'Muted Trumpet', 'French Horn', 'Brass Section', 'Synth Brass 1',
  'Synth Brass 2', 'Soprano Sax', 'Alto Sax', 'Tenor Sax', 'Baritone Sax', 'Oboe', 'English Horn', 'Bassoon',
  'Clarinet', 'Piccolo', 'Flute', 'Recorder', 'Pan Flute', 'Blown Bottle', 'Shakuhachi', 'Whistle', 'Ocarina',
  'Lead 1 (square)', 'Lead 2 (sawtooth)', 'Lead 3 (calliope)', 'Lead 4 (chiff)', 'Lead 5 (charang)',
  'Lead 6 (voice)', 'Lead 7 (fifths)', 'Lead 8 (bass + lead)', 'Pad 1 (new age)', 'Pad 2 (warm)',
  'Pad 3 (polysynth)', 'Pad 4 (choir)', 'Pad 5 (bowed)', 'Pad 6 (metallic)', 'Pad 7 (halo)', 'Pad 8 (sweep)',
  'FX 1 (rain)', 'FX 2 (soundtrack)', 'FX 3 (crystal)', 'FX 4 (atmosphere)', 'FX 5 (brightness)', 'FX 6 (goblins)',
  'FX 7 (echoes)', 'FX 8 (sci-fi)', 'Sitar', 'Banjo', 'Shamisen', 'Koto', 'Kalimba', 'Bagpipe', 'Fiddle', 'Shanai',
  'Tinkle Bell', 'Agogo', 'Steel Drums', 'Woodblock', 'Taiko Drum', 'Melodic Tom', 'Synth Drum', 'Reverse Cymbal',
  'Guitar Fret Noise', 'Breath Noise', 'Seashore', 'Bird Tweet', 'Telephone Ring', 'Helicopter', 'Applause', 'Gunshot',
];

export const gmInstrumentName = (program: number | null | undefined) =>
  (program != null && GM_INSTRUMENTS[program]) || null;

export type PresetSource = 'name' | 'instrument' | 'pitch';

export interface TrackPreset {
  source: PresetSource;
  volume: number;
  envelope: string | null;
  family: Family;
  /** What was recognised: "Clarinet", or "Mid-low register" when only the pitch is known. */
  label: string;
  /** Pitch half of the playing time is below; only for source 'pitch'. */
  median?: number;
}

const titleCase = (text: string) => text.replace(/(^|[\s-])\S/g, c => c.toUpperCase());

/** The full name, not an abbreviation that matched ("vln" -> Violin); a longer match is more exact ("marimba"). */
const matchLabel = (match: InstrumentMatch) => titleCase(match.key.length >= 5 ? match.key : match.keys[0]);

/** Pitch half of the playing time is below (long notes count more than short ones), or null without notes. */
export function medianPitch(notes: ArrayLike<number[]>): number | null {
  const durations = new Float64Array(128);
  let total = 0;
  for (let i = 0; i < notes.length; i++) {
    const [start, end, pitch] = notes[i];
    const length = Math.max(0, end - start);
    durations[pitch] += length;
    total += length;
  }
  if (total <= 0) return null;
  let median = 0;
  for (let sum = 0; median < 127; median++) {
    sum += durations[median];
    if (sum >= total / 2) break;
  }
  return median;
}

/** Matches the name presets: C2 tuba 0.5, C3 cello 0.6, C4 0.8, C5 and up violin/flute 1.0. */
function volumeForPitch(median: number) {
  const points: [number, number][] = [[36, 0.5], [48, 0.6], [60, 0.8], [72, 1.0]];
  if (median <= points[0][0]) return points[0][1];
  for (let i = 1; i < points.length; i++) {
    const [pitch, volume] = points[i];
    const [previousPitch, previousVolume] = points[i - 1];
    if (median <= pitch) {
      return Math.round((previousVolume + (volume - previousVolume) * (median - previousPitch) / (pitch - previousPitch)) * 20) / 20;
    }
  }
  return points[points.length - 1][1];
}

const registerName = (median: number) =>
  `${median < 48 ? 'Low' : median < 60 ? 'Mid-low' : median < 72 ? 'Middle' : 'High'} register`;

export interface TrackIdentity { name: string; unnamed: boolean; nameFromProgram: boolean; program: number | null }

/**
 * The automatic settings for a track: from its name, else from its MIDI instrument, else (volume only) from the
 * register. null = nothing to apply, or percussion (left alone).
 */
export function trackPreset(track: TrackIdentity, notes: ArrayLike<number[]>): TrackPreset | null {
  const fromName = track.unnamed || track.nameFromProgram ? null : instrumentMatch(track.name);
  if (fromName) {
    return fromName.volume == null ? null
      : { source: 'name', volume: fromName.volume, envelope: fromName.envelope, family: fromName.family, label: matchLabel(fromName) };
  }
  const instrument = gmInstrumentName(track.program);
  const fromProgram = instrument ? instrumentMatch(instrument) : null;
  if (fromProgram) {
    return fromProgram.volume == null ? null
      : { source: 'instrument', volume: fromProgram.volume, envelope: fromProgram.envelope, family: fromProgram.family, label: matchLabel(fromProgram) };
  }
  const median = medianPitch(notes);
  return median == null ? null
    : { source: 'pitch', volume: volumeForPitch(median), envelope: null, family: 'Other', label: registerName(median), median };
}

/** Hover text for the source icon: how the instrument of the track was identified. */
export function sourceText(track: TrackIdentity, preset: TrackPreset) {
  const label = preset.label.toLowerCase();
  if (preset.source === 'name') {
    return `Identified by its name: the track is called "${track.name}", so it is treated as ${label}.`;
  }
  if (preset.source === 'instrument') {
    return `Identified by its MIDI instrument: the track sets "${gmInstrumentName(track.program)}", so it is treated as ${label}`
      + (track.nameFromProgram ? ' (the file gives the track no name).' : `; its name "${track.name}" names no instrument.`);
  }
  const why = track.nameFromProgram
    ? `the file gives the track no name, and its MIDI instrument "${track.name}" is not one the automatic settings know`
    : `neither the name "${track.name}" nor a MIDI instrument tells the instrument`;
  return `Identified by pitch: ${why}. It plays mostly around ${noteName(preset.median ?? 60)} (${label}), and its volume is set to match.`;
}

/** Family of a track for the mixer: from its preset, or from a percussion name. */
export function trackFamily(track: TrackIdentity, preset: TrackPreset | null, drumOnly: boolean): Family {
  if (drumOnly) return 'Percussion';
  if (preset) return preset.family;
  const match = instrumentMatch(track.nameFromProgram ? '' : track.name) ?? instrumentMatch(gmInstrumentName(track.program) ?? '');
  return match?.family ?? 'Other';
}
