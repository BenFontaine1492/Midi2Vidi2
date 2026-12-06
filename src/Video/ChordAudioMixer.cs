using System.Runtime.InteropServices;
using Midi2Vidi.Midi;

namespace Midi2Vidi.Video;

/// <summary>
/// Audio for chord mode: every note of a track is played from its recording and all of them are mixed together,
/// while the picture (rendered separately) shows only the highest note.
/// The audio of each recorded note is extracted once into the clip cache as raw 32-bit float PCM.
/// </summary>
public sealed class ChordAudioMixer
{
    private const int SampleRate = 48_000;
    private const int Channels = 2;
    private const double FadeSeconds = 0.005;

    private readonly string sourceVideoPath;
    private readonly MediaInfo sourceInfo;
    private readonly NoteSampleLibrary sampleLibrary;
    private readonly string cacheDirectory;

    public ChordAudioMixer(string sourceVideoPath, MediaInfo sourceInfo, NoteSampleLibrary sampleLibrary, string cacheDirectory)
    {
        this.sourceVideoPath = sourceVideoPath;
        this.sourceInfo = sourceInfo;
        this.sampleLibrary = sampleLibrary;
        this.cacheDirectory = cacheDirectory;
    }

    /// <summary>
    /// Mixes all notes into raw stereo float PCM (48 kHz) lasting <paramref name="lengthSeconds"/>.
    /// Note times are seconds of the output video; a note may start before 0 (cut by a preview window),
    /// then it is heard from the matching point inside its recording.
    /// </summary>
    /// <param name="balanceVolume">
    /// Make notes quieter by 1/sqrt(number of notes sounding together), so chords are about as loud as single notes.
    /// </param>
    public async Task MixAsync(
        IReadOnlyList<NoteEvent> notes, double lengthSeconds, bool balanceVolume, string rawOutputPath,
        CancellationToken cancellationToken = default)
    {
        var totalFrames = FrameAlignedSampleIndex(lengthSeconds);

        var placedNotes = new List<PlacedNote>();
        var unplayable = 0;
        foreach (var note in notes)
        {
            if (!sampleLibrary.TryResolve(note.Pitch, out var sample, out _))
            {
                unplayable++;
                continue;
            }

            var start = FrameAlignedSampleIndex(note.StartSeconds);
            var end = FrameAlignedSampleIndex(note.EndSeconds);
            if (end > start && end > 0 && start < totalFrames)
            {
                placedNotes.Add(new PlacedNote(sample, start, end));
            }
        }

        var audioBySample = await LoadSampleAudioAsync(placedNotes.Select(note => note.Sample).Distinct().ToList(), cancellationToken);

        // A note sounds until it ends or its recording runs out, whatever comes first.
        var soundEnds = placedNotes
            .Select(note => Math.Min(note.End, note.Start + audioBySample[note.Sample.SampleIndex].Length / Channels))
            .ToList();
        var gains = balanceVolume ? BalancedGains(placedNotes, soundEnds) : Enumerable.Repeat(1.0, placedNotes.Count).ToList();

        cancellationToken.ThrowIfCancellationRequested();
        var mix = new float[checked((int)(totalFrames * Channels))];
        var fadeFrames = Math.Max(1.0, FadeSeconds * SampleRate);
        for (var noteIndex = 0; noteIndex < placedNotes.Count; noteIndex++)
        {
            var (sample, start, _) = placedNotes[noteIndex];
            var audio = audioBySample[sample.SampleIndex];
            var soundEnd = soundEnds[noteIndex];
            var from = Math.Max(start, 0);
            var to = Math.Min(soundEnd, totalFrames);
            for (var frame = from; frame < to; frame++)
            {
                // Short fades at the start, at the end and where a preview window cuts into the note avoid clicks.
                var envelope = Math.Min(1.0, Math.Min(
                    (frame - from + 1) / fadeFrames,
                    (soundEnd - frame) / fadeFrames));
                var gain = (float)(gains[noteIndex] * envelope);
                var source = (frame - start) * Channels;
                var target = frame * Channels;
                mix[target] += audio[source] * gain;
                mix[target + 1] += audio[source + 1] * gain;
            }
        }

        await using var stream = File.Create(rawOutputPath);
        stream.Write(MemoryMarshal.AsBytes(mix.AsSpan()));

        var description = balanceVolume ? "balanced volume" : "full volume per note";
        Console.WriteLine($"Chord mode: {placedNotes.Count} note(s) mixed ({description}).");
        if (unplayable > 0)
        {
            Console.WriteLine($"Warning: {unplayable} note(s) had no recording and are silent.");
        }
    }

    /// <summary>Puts the mixed audio under the (picture-only) rendered video. A limiter catches peaks of loud chords.</summary>
    public static Task MuxAsync(string videoPath, string rawAudioPath, string outputPath, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        return FFmpeg.RunAsync(new[]
        {
            "-i", videoPath,
            "-f", "f32le", "-ar", SampleRate.ToString(FFmpeg.Invariant), "-ac", Channels.ToString(FFmpeg.Invariant),
            "-i", rawAudioPath,
            "-map", "0:v", "-map", "1:a",
            "-c:v", "copy",
            "-af", "alimiter=limit=0.95:level=0",
            "-c:a", "aac", "-b:a", "192k",
            "-movflags", "+faststart",
            outputPath,
        }, cancellationToken);
    }

    private readonly record struct PlacedNote(NoteSample Sample, long Start, long End);

    /// <summary>
    /// Same rounding as the video: times snap to the frame grid, so the sound of a note starts exactly
    /// on the frame where its picture starts.
    /// </summary>
    private long FrameAlignedSampleIndex(double seconds)
    {
        var frame = Math.Round(seconds * sourceInfo.FpsNumerator / sourceInfo.FpsDenominator, MidpointRounding.AwayFromZero);
        return (long)Math.Round(frame * sourceInfo.FpsDenominator / sourceInfo.FpsNumerator * SampleRate, MidpointRounding.AwayFromZero);
    }

    /// <summary>1/sqrt(highest number of notes sounding at the same time during each note).</summary>
    private static List<double> BalancedGains(IReadOnlyList<PlacedNote> notes, IReadOnlyList<long> soundEnds)
    {
        // Step function of the number of sounding notes: (position, count from here on).
        var changes = new SortedDictionary<long, int>();
        for (var index = 0; index < notes.Count; index++)
        {
            if (soundEnds[index] <= notes[index].Start)
            {
                continue;
            }

            changes[notes[index].Start] = changes.GetValueOrDefault(notes[index].Start) + 1;
            changes[soundEnds[index]] = changes.GetValueOrDefault(soundEnds[index]) - 1;
        }

        var positions = new List<long>(changes.Count);
        var counts = new List<int>(changes.Count);
        var running = 0;
        foreach (var (position, delta) in changes)
        {
            running += delta;
            positions.Add(position);
            counts.Add(running);
        }

        var gains = new List<double>(notes.Count);
        for (var index = 0; index < notes.Count; index++)
        {
            var maxCount = 1;
            var step = positions.BinarySearch(notes[index].Start);
            for (step = step >= 0 ? step : ~step - 1; step >= 0 && step < positions.Count && positions[step] < soundEnds[index]; step++)
            {
                maxCount = Math.Max(maxCount, counts[step]);
            }

            gains.Add(1.0 / Math.Sqrt(maxCount));
        }

        return gains;
    }

    private async Task<Dictionary<int, float[]>> LoadSampleAudioAsync(
        IReadOnlyList<NoteSample> samples, CancellationToken cancellationToken)
    {
        var result = new Dictionary<int, float[]>();
        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2),
            CancellationToken = cancellationToken,
        };

        await Parallel.ForEachAsync(samples, parallelOptions, async (sample, sampleCancellationToken) =>
        {
            var cachedPath = Path.Combine(cacheDirectory, $"audio{sample.SampleIndex:D3}.f32");
            if (!File.Exists(cachedPath))
            {
                var temporaryPath = Path.Combine(cacheDirectory, $"tmp_{Guid.NewGuid():N}.f32");
                try
                {
                    await FFmpeg.RunAsync(new[]
                    {
                        "-ss", FFmpeg.Format(sample.StartSeconds),
                        "-t", FFmpeg.Format(sample.LengthSeconds),
                        "-i", sourceVideoPath,
                        "-vn",
                        "-af", $"aresample={SampleRate},aformat=sample_fmts=flt:channel_layouts=stereo",
                        "-f", "f32le", "-ar", SampleRate.ToString(FFmpeg.Invariant), "-ac", Channels.ToString(FFmpeg.Invariant),
                        temporaryPath,
                    }, sampleCancellationToken);
                    File.Move(temporaryPath, cachedPath, overwrite: true);
                }
                finally
                {
                    FFmpeg.TryDelete(temporaryPath);
                }
            }

            var bytes = await File.ReadAllBytesAsync(cachedPath, sampleCancellationToken);
            var audio = MemoryMarshal.Cast<byte, float>(bytes.AsSpan(0, bytes.Length / (sizeof(float) * Channels) * sizeof(float) * Channels)).ToArray();
            lock (result)
            {
                result[sample.SampleIndex] = audio;
            }
        });

        return result;
    }
}
