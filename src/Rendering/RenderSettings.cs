using System.Globalization;
using Midi2Vidi.Video;

namespace Midi2Vidi.Rendering;

/// <summary>Everything that controls one render. Filled from the command line or from the GUI.</summary>
public sealed class RenderSettings
{
    public string MidiPath { get; set; } = "assets/fuchs.mid";
    public string VideoPath { get; set; } = "assets/notes.mp4";
    public string TimestampsPath { get; set; } = "assets/notesTimestamps.txt";
    public string? OutputPath { get; set; }

    /// <summary>Tracks to render; several tracks become one split-screen video with mixed audio.</summary>
    public List<int> TrackIndices { get; } = new();

    /// <summary>MIDI pitch of the first recorded note in the video (62 = D4).</summary>
    public int BasePitch { get; set; } = 62;

    /// <summary>
    /// The recording a track plays from, per track index. Tracks without an entry use <see cref="VideoPath"/>,
    /// <see cref="TimestampsPath"/> and <see cref="BasePitch"/>.
    /// </summary>
    public Dictionary<int, RecordingSource> TrackRecordings { get; } = new();

    public RecordingSource RecordingFor(int trackIndex) =>
        TrackRecordings.GetValueOrDefault(trackIndex) ?? new RecordingSource(VideoPath, TimestampsPath, BasePitch);

    /// <summary>Extra semitones per track index, added on top of <see cref="Transpose"/>.</summary>
    public Dictionary<int, int> TrackTransposes { get; } = new();

    /// <summary>Notes to drop from a track before rendering.</summary>
    public List<NoteExclusion> ExcludedNotes { get; } = new();

    /// <summary>Volume factor per track index for the mix of several tracks (missing = 1.0).</summary>
    public Dictionary<int, double> TrackVolumes { get; } = new();

    /// <summary>Tracks that are heard but get no picture (no tile in the split screen).</summary>
    public HashSet<int> HiddenTracks { get; } = new();

    /// <summary>Semitones added to every MIDI note before it is matched to a recording (12 = one octave up).</summary>
    public int Transpose { get; set; }

    /// <summary>Change of the song tempo in BPM (e.g. -20 = slower); the whole song is stretched proportionally.</summary>
    public double BpmOffset { get; set; }

    /// <summary>Seconds added to every recording's start time (positive = later, skips the pick attack).</summary>
    public double SampleOffsetSeconds { get; set; }

    public bool IncludeDrums { get; set; } = true;

    /// <summary>
    /// Chord mode: the picture still shows the highest note, but every note that is played can be heard.
    /// </summary>
    public bool ChordMode { get; set; }

    /// <summary>In chord mode: make notes that sound together quieter, so chords are about as loud as single notes.</summary>
    public bool BalanceChordVolume { get; set; }

    /// <summary>
    /// Keep showing the last frame of a note during the pause until the next note, instead of a black screen.
    /// Avoids flickering when notes are separated by very short pauses. The sound is not changed.
    /// </summary>
    public bool HoldLastFrame { get; set; }

    /// <summary>
    /// A split-screen video must fit into a 16:9 box this many pixels high (1080 = 1920x1080): with many tracks the
    /// tiles are scaled down. 0 = no limit (every tile keeps the size of the recording).
    /// </summary>
    public int MaxSplitScreenHeight { get; set; } = 1080;

    /// <summary>
    /// Easter egg: invert the colors of the finished video wherever <see cref="BadAppleVideoPath"/> is black
    /// (a black-and-white silhouette video such as "Bad Apple!!"). The sound is not changed.
    /// </summary>
    public bool BadApplify { get; set; }

    /// <summary>The silhouette video for <see cref="BadApplify"/>. It is not included and must be supplied by the user.</summary>
    public string BadAppleVideoPath { get; set; } = "assets/badapple.mp4";

    /// <summary>
    /// Attack/decay/sustain/release of every note, for tracks without their own entry in <see cref="TrackEnvelopes"/>.
    /// The release lets notes ring on instead of stopping abruptly.
    /// </summary>
    public AdsrEnvelope Envelope { get; set; } = AdsrEnvelope.None;

    /// <summary>Envelope per track index; overrides <see cref="Envelope"/> for that track.</summary>
    public Dictionary<int, AdsrEnvelope> TrackEnvelopes { get; } = new();

    public AdsrEnvelope EnvelopeFor(int trackIndex) => TrackEnvelopes.GetValueOrDefault(trackIndex, Envelope);

    /// <summary>
    /// Tracks whose notes, when held longer than their recording sounds, repeat a steady part of the recording
    /// instead of falling silent. The picture keeps the last frame meanwhile.
    /// </summary>
    public HashSet<int> LoopedTracks { get; } = new();

    /// <summary>When set, only this part of the song (in seconds of the finished video) is rendered.</summary>
    public double? PreviewStartSeconds { get; set; }

    public double PreviewLengthSeconds { get; set; } = 10;

    /// <summary>
    /// A preview must fit into a 16:9 box this many pixels high (240 = 426x240), so it renders fast.
    /// 0 = the same size as the full video. Not used for a full render.
    /// </summary>
    public int PreviewHeight { get; set; } = 240;
}

/// <summary>
/// An instrument recording: a video of every note played once, the timestamps where each note starts, and the MIDI
/// pitch of the first note. Tracks with equal recordings share their clips.
/// </summary>
public sealed record RecordingSource(string VideoPath, string TimestampsPath, int BasePitch);

/// <summary>A note to remove from one track: an exact note like "G3", or a note name like "G" for all octaves.</summary>
public sealed record NoteExclusion(int TrackIndex, int PitchClass, int? Octave, string Text)
{
    private static readonly Dictionary<char, int> NaturalPitchClasses = new()
    {
        ['C'] = 0, ['D'] = 2, ['E'] = 4, ['F'] = 5, ['G'] = 7, ['A'] = 9, ['B'] = 11,
    };

    /// <summary>MIDI 60 = C4, matching the note names in the track list.</summary>
    public bool Matches(int pitch) =>
        pitch % 12 == PitchClass && (Octave is null || pitch / 12 - 1 == Octave);

    /// <summary>Parses a note name for one track, e.g. "G3", "F#2", "Bb" or "G".</summary>
    public static NoteExclusion Parse(int trackIndex, string note)
    {
        note = note.Trim();
        var error = $"Unknown note '{note}' to exclude from track {trackIndex} (use names like G3, F#2 or Bb).";
        if (note.Length == 0 || !NaturalPitchClasses.TryGetValue(char.ToUpperInvariant(note[0]), out var pitchClass))
        {
            throw new ArgumentException(error);
        }

        var rest = note[1..];
        if (rest.StartsWith('#'))
        {
            pitchClass = (pitchClass + 1) % 12;
            rest = rest[1..];
        }
        else if (rest.StartsWith('b'))
        {
            pitchClass = (pitchClass + 11) % 12;
            rest = rest[1..];
        }

        int? octave = null;
        if (rest.Length > 0)
        {
            if (!int.TryParse(rest, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsedOctave))
            {
                throw new ArgumentException(error);
            }

            octave = parsedOctave;
        }

        return new NoteExclusion(trackIndex, pitchClass, octave, note);
    }
}
