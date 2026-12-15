using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Midi2Vidi.Midi;

namespace Midi2Vidi.Video;

/// <summary>
/// Builds the sound of a track separately from the picture: every note is played from its recording, shaped by an
/// <see cref="AdsrEnvelope"/>, and all of them are mixed together. Used for chord mode (every note of a chord is heard
/// while the picture shows the highest one) and whenever an envelope is set (the release of a note rings on under the
/// next notes, which the clip-by-clip audio of the picture cannot do).
/// The audio of each recorded note is extracted once into the clip cache as raw 32-bit float PCM.
/// </summary>
public sealed class NoteAudioMixer
{
    private const int SampleRate = 48_000;
    private const int Channels = 2;
    private const double FadeSeconds = AdsrEnvelope.MinimumFadeSeconds;

    private readonly string sourceVideoPath;
    private readonly MediaInfo sourceInfo;
    private readonly NoteSampleLibrary sampleLibrary;
    private readonly string cacheDirectory;

    /// <summary>
    /// The audio of every recorded note, loaded once and shared: several tracks may be mixed at the same time,
    /// and must neither extract the same note twice at once nor each hold their own copy.
    /// </summary>
    private readonly ConcurrentDictionary<int, Lazy<Task<float[]>>> loadedAudio = new();

    /// <summary>The sustain loop of every recorded note (null: nothing to loop), found once and shared like the audio.</summary>
    private readonly ConcurrentDictionary<int, Lazy<SustainLoop?>> sustainLoops = new();

    public NoteAudioMixer(string sourceVideoPath, MediaInfo sourceInfo, NoteSampleLibrary sampleLibrary, string cacheDirectory)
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
    /// <param name="envelope">Volume shape of each note; its release continues after the note ends.</param>
    /// <param name="loopHeldNotes">
    /// A note held longer than its recording sounds repeats a steady part of the recording (<see cref="SustainLoop"/>)
    /// instead of falling silent.
    /// </param>
    /// <param name="log">Where to write the summary lines (default: the console).</param>
    public async Task MixAsync(
        IReadOnlyList<NoteEvent> notes, double lengthSeconds, bool balanceVolume, AdsrEnvelope envelope,
        string rawOutputPath, CancellationToken cancellationToken = default, Action<string>? log = null,
        bool loopHeldNotes = false)
    {
        log ??= line => Console.WriteLine(line);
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

        // Notes held past the sounding part of their recording repeat its sustain loop, when looping is on.
        var loops = placedNotes
            .Select(note => loopHeldNotes ? SustainLoopOf(note.Sample, audioBySample[note.Sample.SampleIndex]) : null)
            .Select((loop, index) => loop is not null && placedNotes[index].End - placedNotes[index].Start > loop.End ? loop : null)
            .ToList();

        // A note is held until it ends, then its release follows; the recording running out stops it earlier,
        // unless the note loops.
        var releaseFrames = (long)Math.Round(envelope.EffectiveReleaseSeconds * SampleRate);
        var recordingEnds = placedNotes
            .Select((note, index) => loops[index] is not null
                ? long.MaxValue
                : note.Start + audioBySample[note.Sample.SampleIndex].Length / Channels)
            .ToList();
        var heldEnds = placedNotes.Select((note, index) => Math.Min(note.End, recordingEnds[index])).ToList();
        var soundEnds = placedNotes.Select((note, index) => Math.Min(note.End + releaseFrames, recordingEnds[index])).ToList();

        // Balancing counts the held part of the notes: a fading release tail should not make the next note quieter.
        var gains = balanceVolume ? BalancedGains(placedNotes, heldEnds) : Enumerable.Repeat(1.0, placedNotes.Count).ToList();

        cancellationToken.ThrowIfCancellationRequested();
        var mix = new float[checked((int)(totalFrames * Channels))];
        var fadeFrames = Math.Max(1.0, FadeSeconds * SampleRate);
        for (var noteIndex = 0; noteIndex < placedNotes.Count; noteIndex++)
        {
            var (sample, start, end) = placedNotes[noteIndex];
            var audio = audioBySample[sample.SampleIndex];
            var loop = loops[noteIndex];
            var soundEnd = soundEnds[noteIndex];
            var from = Math.Max(start, 0);
            var to = Math.Min(soundEnd, totalFrames);
            var levelAtRelease = envelope.HeldLevel((end - start) / (double)SampleRate);
            for (var frame = from; frame < to; frame++)
            {
                var level = frame < end
                    ? envelope.HeldLevel((frame - start) / (double)SampleRate)
                    : levelAtRelease * (1 - (frame - end) / (double)releaseFrames);

                // Short fades where a preview window cuts into the note, where the recording runs out and at the
                // end of the video avoid clicks.
                var cutFade = Math.Min(1.0, Math.Min(
                    (frame - from + 1) / fadeFrames,
                    (to - frame) / fadeFrames));
                var gain = (float)(gains[noteIndex] * Math.Max(0, level) * cutFade);
                var target = frame * Channels;
                if (loop is null)
                {
                    var source = (frame - start) * Channels;
                    mix[target] += audio[source] * gain;
                    mix[target + 1] += audio[source + 1] * gain;
                }
                else
                {
                    mix[target] += loop.Read(frame - start, 0) * gain;
                    mix[target + 1] += loop.Read(frame - start, 1) * gain;
                }
            }
        }

        await using var stream = File.Create(rawOutputPath);
        stream.Write(MemoryMarshal.AsBytes(mix.AsSpan()));

        var description = balanceVolume ? "balanced volume" : "full volume per note";
        log($"Audio: {placedNotes.Count} note(s) mixed ({description}"
            + (envelope.IsNeutral ? ")." : $"; {envelope})."));
        var loopedCount = loops.Count(loop => loop is not null);
        if (loopedCount > 0)
        {
            log($"Audio: {loopedCount} note(s) held longer than their recording were looped.");
        }

        if (unplayable > 0)
        {
            log($"Warning: {unplayable} note(s) had no recording and are silent.");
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
            "-af", "alimiter=limit=0.95:level=0:latency=1",
            "-c:a", "aac", "-b:a", "192k",
            "-movflags", "+faststart",
            outputPath,
        }, cancellationToken);
    }

    private SustainLoop? SustainLoopOf(NoteSample sample, float[] audio) =>
        sustainLoops
            .GetOrAdd(sample.SampleIndex, _ => new Lazy<SustainLoop?>(() => SustainLoop.Find(audio, Channels, SampleRate)))
            .Value;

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

        await Parallel.ForEachAsync(samples, parallelOptions, async (sample, _) =>
        {
            // The render's token, not the loop's: the loaded audio is shared with other tracks' mixes.
            var audio = await loadedAudio
                .GetOrAdd(sample.SampleIndex, index => new Lazy<Task<float[]>>(() => LoadOneSampleAsync(sample, cancellationToken)))
                .Value;
            lock (result)
            {
                result[sample.SampleIndex] = audio;
            }
        });

        return result;
    }

    private async Task<float[]> LoadOneSampleAsync(NoteSample sample, CancellationToken cancellationToken)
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
                }, cancellationToken);
                File.Move(temporaryPath, cachedPath, overwrite: true);
            }
            finally
            {
                FFmpeg.TryDelete(temporaryPath);
            }
        }

        var bytes = await File.ReadAllBytesAsync(cachedPath, cancellationToken);
        return MemoryMarshal.Cast<byte, float>(
            bytes.AsSpan(0, bytes.Length / (sizeof(float) * Channels) * sizeof(float) * Channels)).ToArray();
    }
}
