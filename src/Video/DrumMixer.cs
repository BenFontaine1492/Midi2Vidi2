using System.Runtime.InteropServices;
using Midi2Vidi.Midi;

namespace Midi2Vidi.Video;

/// <summary>
/// Plays the notes of the General MIDI drum channel with the fixed one-shot samples in assets/drums and mixes them
/// into one audio layer, which is then laid under the finished video. Drums have no picture of their own.
/// Each sample is decoded once into the cache as raw 32-bit float PCM and normalized to the same peak.
/// </summary>
public sealed class DrumMixer
{
    private const int SampleRate = 48_000;
    private const int Channels = 2;
    private const double FadeSeconds = 0.005;

    /// <summary>A drum sound of the kit: its file in assets/drums and its level relative to the other drums.</summary>
    private sealed record DrumSound(string FileName, double Level);

    private static readonly DrumSound Kick = new("kick.wav", 1.0);
    private static readonly DrumSound SideStick = new("side-stick.wav", 0.7);
    private static readonly DrumSound Snare = new("snare.wav", 0.9);
    private static readonly DrumSound Clap = new("clap.wav", 0.7);
    private static readonly DrumSound HihatClosed = new("hihat-closed.wav", 0.5);
    private static readonly DrumSound HihatPedal = new("hihat-pedal.wav", 0.45);
    private static readonly DrumSound HihatOpen = new("hihat-open.wav", 0.5);
    private static readonly DrumSound TomLow = new("tom-low.wav", 0.8);
    private static readonly DrumSound TomMid = new("tom-mid.wav", 0.8);
    private static readonly DrumSound TomHigh = new("tom-high.wav", 0.8);
    private static readonly DrumSound Crash = new("crash.wav", 0.55);
    private static readonly DrumSound Ride = new("ride.wav", 0.45);
    private static readonly DrumSound Cowbell = new("cowbell.wav", 0.5);
    private static readonly DrumSound Conga = new("conga.wav", 0.7);
    private static readonly DrumSound Bongo = new("bongo.wav", 0.7);
    private static readonly DrumSound Claves = new("claves.wav", 0.5);
    private static readonly DrumSound Maracas = new("maracas.wav", 0.4);
    private static readonly DrumSound Triangle = new("triangle.wav", 0.4);

    /// <summary>General MIDI percussion key map (note number -> sound). Similar instruments share a sample.</summary>
    private static readonly Dictionary<int, DrumSound> KeyMap = new()
    {
        [35] = Kick, [36] = Kick,
        [37] = SideStick,
        [38] = Snare, [40] = Snare,
        [39] = Clap,
        [41] = TomLow, [43] = TomLow,
        [45] = TomMid, [47] = TomMid,
        [48] = TomHigh, [50] = TomHigh,
        [42] = HihatClosed, [44] = HihatPedal, [46] = HihatOpen,
        [49] = Crash, [52] = Crash, [55] = Crash, [57] = Crash,
        [51] = Ride, [53] = Ride, [59] = Ride,
        [54] = Maracas, // tambourine
        [56] = Cowbell, [67] = Cowbell, [68] = Cowbell, // agogo
        [60] = Bongo, [61] = Bongo,
        [62] = Conga, [63] = Conga, [64] = Conga,
        [65] = TomHigh, [66] = TomMid, // timbales
        [69] = Maracas, [70] = Maracas, [73] = Maracas, [74] = Maracas, // cabasa, guiro
        [75] = Claves, [76] = Claves, [77] = Claves, // wood blocks
        [80] = Triangle, [81] = Triangle,
    };

    /// <summary>A closed or pedal hi-hat stops an open hi-hat that is still ringing, as on a real hi-hat.</summary>
    private static readonly HashSet<DrumSound> HihatChokers = new() { HihatClosed, HihatPedal };

    private readonly string drumsDirectory;
    private readonly string cacheDirectory;
    private readonly MediaInfo sourceInfo;

    /// <param name="sourceInfo">The instrument recording; its frame rate sets the grid the hits are snapped to.</param>
    public DrumMixer(string projectDirectory, string cacheRoot, MediaInfo sourceInfo)
    {
        drumsDirectory = Path.Combine(projectDirectory, "assets", "drums");
        cacheDirectory = Path.Combine(cacheRoot, "drums");
        this.sourceInfo = sourceInfo;
    }

    /// <summary>True for notes that are drum hits (MIDI channel 10).</summary>
    public static bool IsDrum(NoteEvent note) => note.Channel == NoteExtractor.DrumChannel;

    /// <summary>
    /// Mixes all drum hits into raw stereo float PCM (48 kHz) lasting <paramref name="lengthSeconds"/>. A hit may start
    /// before 0 (cut by a preview window); it is then heard from the matching point of its sample.
    /// </summary>
    /// <param name="volumes">Volume factor per track index (missing = 1).</param>
    public async Task MixAsync(
        IReadOnlyList<NoteEvent> hits, IReadOnlyDictionary<int, double> volumes, double lengthSeconds,
        string rawOutputPath, CancellationToken cancellationToken = default)
    {
        var totalFrames = (long)Math.Round(lengthSeconds * SampleRate);
        var placed = new List<(DrumSound Sound, long Start, double Gain)>();
        var unmapped = new SortedSet<int>();
        foreach (var hit in hits.OrderBy(hit => hit.StartSeconds))
        {
            if (!KeyMap.TryGetValue(hit.Pitch, out var sound))
            {
                unmapped.Add(hit.Pitch);
                continue;
            }

            var gain = sound.Level * (hit.Velocity / 127.0) * volumes.GetValueOrDefault(hit.TrackIndex, 1.0);
            placed.Add((sound, FrameAlignedSampleIndex(hit.StartSeconds), gain));
        }

        var audioBySound = await LoadSamplesAsync(placed.Select(hit => hit.Sound).Distinct().ToList(), cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        var mix = new float[checked((int)(totalFrames * Channels))];
        var fadeFrames = FadeSeconds * SampleRate;
        for (var index = 0; index < placed.Count; index++)
        {
            var (sound, start, gain) = placed[index];
            var audio = audioBySound[sound];
            var end = start + audio.Length / Channels;

            if (sound == HihatOpen)
            {
                var choke = placed.Skip(index + 1).FirstOrDefault(other => HihatChokers.Contains(other.Sound) && other.Start > start);
                if (choke.Sound is not null)
                {
                    end = Math.Min(end, choke.Start);
                }
            }

            var from = Math.Max(start, 0);
            var to = Math.Min(end, totalFrames);
            for (var frame = from; frame < to; frame++)
            {
                // Short fades where a preview window cuts into a hit, where a hi-hat is choked and at the end of the video.
                var fade = (float)Math.Min(1.0, Math.Min(
                    start < 0 ? (frame - from + 1) / fadeFrames : 1.0,
                    (to - frame) / fadeFrames));
                var source = (frame - start) * Channels;
                var target = frame * Channels;
                var frameGain = (float)gain * fade;
                mix[target] += audio[source] * frameGain;
                mix[target + 1] += audio[source + 1] * frameGain;
            }
        }

        await using (var stream = File.Create(rawOutputPath))
        {
            stream.Write(MemoryMarshal.AsBytes(mix.AsSpan()));
        }

        Console.WriteLine($"Drums: {placed.Count} hit(s) mixed.");
        if (unmapped.Count > 0)
        {
            Console.WriteLine($"Note: drum note(s) {string.Join(", ", unmapped)} have no sound in the kit and are silent.");
        }
    }

    /// <summary>
    /// Same rounding as the video and <see cref="NoteAudioMixer"/>: a hit snaps to the frame grid, so it lands exactly
    /// where the notes of the instrument (whose clips start on whole frames) land. Exact times would be up to half a
    /// frame off from them, a different amount on every note, which sounds like sloppy timing against the drums.
    /// </summary>
    private long FrameAlignedSampleIndex(double seconds)
    {
        var frame = Math.Round(seconds * sourceInfo.FpsNumerator / sourceInfo.FpsDenominator, MidpointRounding.AwayFromZero);
        return (long)Math.Round(frame * sourceInfo.FpsDenominator / sourceInfo.FpsNumerator * SampleRate, MidpointRounding.AwayFromZero);
    }

    private async Task<Dictionary<DrumSound, float[]>> LoadSamplesAsync(
        IReadOnlyList<DrumSound> sounds, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(cacheDirectory);
        var result = new Dictionary<DrumSound, float[]>();
        foreach (var sound in sounds)
        {
            var sourcePath = Path.Combine(drumsDirectory, sound.FileName);
            if (!File.Exists(sourcePath))
            {
                throw new FileNotFoundException($"Drum sample missing: assets/drums/{sound.FileName}");
            }

            // The cache name includes size and date, so a replaced sample is decoded again.
            var file = new FileInfo(sourcePath);
            var cachedPath = Path.Combine(cacheDirectory,
                $"{Path.GetFileNameWithoutExtension(sound.FileName)}_{file.Length}_{file.LastWriteTimeUtc.Ticks}.f32");
            if (!File.Exists(cachedPath))
            {
                var temporaryPath = Path.Combine(cacheDirectory, $"tmp_{Guid.NewGuid():N}.f32");
                try
                {
                    await FFmpeg.RunAsync(new[]
                    {
                        "-i", sourcePath,
                        "-af", $"aresample={SampleRate},aformat=sample_fmts=flt:channel_layouts=stereo",
                        "-f", "f32le", "-ar", SampleRate.ToString(FFmpeg.Invariant), "-ac", Channels.ToString(FFmpeg.Invariant),
                        temporaryPath,
                    }, cancellationToken);
                    File.Move(temporaryPath, cachedPath, overwrite: true);
                }
                finally
                {
                    FFmpeg.TryDelete(temporaryPath);
                }
            }

            var bytes = await File.ReadAllBytesAsync(cachedPath, cancellationToken);
            var audio = MemoryMarshal.Cast<byte, float>(
                bytes.AsSpan(0, bytes.Length / (sizeof(float) * Channels) * sizeof(float) * Channels)).ToArray();

            // The samples come from different sources: bring them all to the same peak, the kit levels do the rest.
            var peak = 0f;
            foreach (var value in audio)
            {
                peak = Math.Max(peak, Math.Abs(value));
            }

            if (peak > 0)
            {
                var scale = 0.9f / peak;
                for (var i = 0; i < audio.Length; i++)
                {
                    audio[i] *= scale;
                }
            }

            result[sound] = audio;
        }

        return result;
    }
}
