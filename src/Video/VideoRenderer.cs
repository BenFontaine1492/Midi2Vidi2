using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Midi2Vidi.Midi;

namespace Midi2Vidi.Video;

/// <summary>
/// Renders a list of timeline segments into one video:
/// every distinct (note, length) clip is cut once into a cache, then all clips are joined with the concat demuxer.
/// </summary>
public sealed class VideoRenderer
{
    private const int AudioSampleRate = 48_000;
    private const double AudioFadeSeconds = 0.005;

    private readonly string sourceVideoPath;
    private readonly MediaInfo sourceInfo;
    private readonly NoteSampleLibrary sampleLibrary;
    private readonly string cacheDirectory;
    private readonly int outputWidth;
    private readonly int outputHeight;
    private readonly bool holdLastFrame;

    /// <summary>
    /// A clip to render: a note sample (or a rest when Sample is null) lasting FrameCount frames.
    /// The last HoldFrames of a note clip are a pause that keeps showing the note's last frame, in silence.
    /// </summary>
    internal sealed record ClipKey(NoteSample? Sample, int FrameCount, int HoldFrames = 0)
    {
        public int NoteFrameCount => FrameCount - HoldFrames;

        public string FileName => Sample is null
            ? $"rest_{FrameCount}.mkv"
            : HoldFrames > 0
                ? $"note{Sample.SampleIndex:D3}_{NoteFrameCount}_hold{HoldFrames}.mkv"
                : $"note{Sample.SampleIndex:D3}_{FrameCount}.mkv";
    }

    /// <param name="holdLastFrame">
    /// Pauses after a note keep showing its last frame instead of a black screen (no flicker between close notes).
    /// </param>
    /// <param name="outputSize">Size of the rendered picture (e.g. smaller for a fast preview); null = the source size.</param>
    public VideoRenderer(
        string sourceVideoPath, MediaInfo sourceInfo, NoteSampleLibrary sampleLibrary, string cacheRootDirectory,
        bool holdLastFrame = false, (int Width, int Height)? outputSize = null)
    {
        this.sourceVideoPath = sourceVideoPath;
        this.sourceInfo = sourceInfo;
        this.sampleLibrary = sampleLibrary;
        this.holdLastFrame = holdLastFrame;

        // yuv420p needs even dimensions.
        var (width, height) = outputSize ?? (sourceInfo.Width, sourceInfo.Height);
        outputWidth = Math.Max(2, width / 2 * 2);
        outputHeight = Math.Max(2, height / 2 * 2);

        // The cache is only valid for this exact source video + timestamps, so key it by their fingerprint.
        cacheDirectory = Path.Combine(cacheRootDirectory, ComputeSourceFingerprint());
        Directory.CreateDirectory(cacheDirectory);
    }

    /// <summary>Clip cache for this source video + timestamps.</summary>
    public string CacheDirectory => cacheDirectory;

    public int OutputWidth => outputWidth;

    public int OutputHeight => outputHeight;

    /// <summary>How many notes of a rendered track were moved by octaves or had no recording at all.</summary>
    public readonly record struct RenderStats(int TransposedSegmentCount, int UnplayableSegmentCount);

    /// <summary>The clips several tracks need, so they can all be rendered in one go (see <see cref="PlanClips"/>).</summary>
    public sealed class ClipBatch
    {
        internal ClipBatch(IReadOnlyList<ClipKey> missingClips, int distinctCount)
        {
            MissingClips = missingClips;
            DistinctCount = distinctCount;
        }

        internal IReadOnlyList<ClipKey> MissingClips { get; }

        /// <summary>Clips that are not in the cache yet and must be rendered.</summary>
        public int MissingCount => MissingClips.Count;

        /// <summary>Different clips needed by all tracks together.</summary>
        public int DistinctCount { get; }
    }

    /// <summary>Share of <c>onProgress</c> that rendering missing clips takes; joining them takes the rest.</summary>
    private const double ClipRenderingShare = 0.85;

    /// <summary>
    /// Finds the clips all the given tracks need that are not cached yet. Rendering them in one batch
    /// (<see cref="RenderClipsAsync"/>) renders a clip shared by
    /// several tracks only once and keeps all workers busy until the last clip.
    /// </summary>
    public ClipBatch PlanClips(IEnumerable<IReadOnlyList<Segment>> tracks)
    {
        var distinctClips = tracks.SelectMany(segments => BuildFrameTimeline(segments).Clips).Distinct().ToList();
        var missingClips = distinctClips.Where(clip => !File.Exists(Path.Combine(cacheDirectory, clip.FileName))).ToList();
        return new ClipBatch(missingClips, distinctClips.Count);
    }

    public async Task RenderClipsAsync(
        ClipBatch batch, CancellationToken cancellationToken = default, Action<double>? onProgress = null)
    {
        Console.WriteLine($"Clips for all tracks: {batch.DistinctCount} distinct, {batch.MissingCount} new to render. "
            + $"Cache: {cacheDirectory}");
        await RenderMissingClipsAsync(batch.MissingClips, cancellationToken, onProgress, line => Console.WriteLine(line));
    }

    /// <summary>
    /// Renders one track. Safe to call for several tracks at the same time once their clips are rendered
    /// (<see cref="PlanClips"/>); a clip that is still missing is rendered here.
    /// </summary>
    /// <param name="onProgress">Optional: called with how far the render is (0..1).</param>
    /// <param name="log">Where to write progress lines (default: the console).</param>
    public async Task<RenderStats> RenderAsync(
        IReadOnlyList<Segment> segments, string outputPath, CancellationToken cancellationToken = default,
        Action<double>? onProgress = null, Action<string>? log = null)
    {
        log ??= line => Console.WriteLine(line);
        var (timeline, stats) = BuildFrameTimeline(segments);
        if (timeline.Count == 0)
        {
            throw new InvalidOperationException("Nothing to render: the selected track has no playable notes.");
        }

        var distinctClips = timeline.Distinct().ToList();
        log($"Timeline: {timeline.Count} clips, {distinctClips.Count} distinct.");

        var missingClips = distinctClips.Where(clip => !File.Exists(Path.Combine(cacheDirectory, clip.FileName))).ToList();
        if (missingClips.Count > 0)
        {
            await RenderMissingClipsAsync(missingClips, cancellationToken,
                onProgress is null ? null : fraction => onProgress(fraction * ClipRenderingShare), log);
        }

        onProgress?.Invoke(ClipRenderingShare);
        var timelineSeconds = FramesToSeconds(timeline.Sum(clip => clip.FrameCount));

        var concatListPath = Path.Combine(cacheDirectory, $"concat_{Guid.NewGuid():N}.txt");
        try
        {
            var concatList = new StringBuilder("ffconcat version 1.0\n");
            foreach (var clip in timeline)
            {
                concatList.Append("file '").Append(clip.FileName).Append("'\n");
                concatList.Append("duration ").Append(FFmpeg.Format(FramesToSeconds(clip.FrameCount))).Append('\n');
            }

            await File.WriteAllTextAsync(concatListPath, concatList.ToString(), cancellationToken);

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
            log("Joining clips...");
            await FFmpeg.RunAsync(new[]
            {
                "-f", "concat", "-safe", "0", "-i", concatListPath,
                "-c:v", "copy",
                // Place the audio by timestamp (the start of each clip), instead of just chaining the samples:
                // any small overlap or gap at a join is dropped or filled, so the audio cannot drift.
                "-af", "aresample=async=1:min_hard_comp=0.001:first_pts=0",
                "-c:a", "aac", "-b:a", "192k",
                "-movflags", "+faststart",
                outputPath,
            }, cancellationToken, onProgress is null || timelineSeconds <= 0
                ? null
                : seconds => onProgress(ClipRenderingShare + (1 - ClipRenderingShare) * Math.Min(1, seconds / timelineSeconds)));
            onProgress?.Invoke(1);
        }
        finally
        {
            FFmpeg.TryDelete(concatListPath);
        }

        return stats;
    }

    /// <summary>
    /// Snaps segment boundaries to the frame grid. Boundaries are rounded on absolute time,
    /// so rounding errors never accumulate into drift on long songs.
    /// </summary>
    private (List<ClipKey> Clips, RenderStats Stats) BuildFrameTimeline(IReadOnlyList<Segment> segments)
    {
        var transposedSegmentCount = 0;
        var unplayableSegmentCount = 0;

        var timeline = new List<ClipKey>();
        foreach (var segment in segments)
        {
            var startFrame = SecondsToFrame(segment.StartSeconds);
            var endFrame = SecondsToFrame(segment.EndSeconds);
            var frameCount = endFrame - startFrame;
            if (frameCount <= 0)
            {
                continue; // shorter than a frame
            }

            NoteSample? sample = null;
            if (segment.Pitch is int pitch)
            {
                if (sampleLibrary.TryResolve(pitch, out var resolvedSample, out var wasTransposed))
                {
                    sample = resolvedSample;
                    if (wasTransposed)
                    {
                        transposedSegmentCount++;
                    }
                }
                else
                {
                    unplayableSegmentCount++;
                }
            }

            if (sample is null && timeline.Count > 0)
            {
                var previous = timeline[^1];
                if (previous.Sample is null)
                {
                    // Merge consecutive rests (e.g. an unplayable note next to a real rest) into one clip.
                    timeline[^1] = previous with { FrameCount = previous.FrameCount + frameCount };
                    continue;
                }

                if (holdLastFrame)
                {
                    // The pause becomes the end of the previous note's clip, which keeps its last frame on screen.
                    timeline[^1] = previous with
                    {
                        FrameCount = previous.FrameCount + frameCount,
                        HoldFrames = previous.HoldFrames + frameCount,
                    };
                    continue;
                }
            }

            timeline.Add(new ClipKey(sample, frameCount));
        }

        return (timeline, new RenderStats(transposedSegmentCount, unplayableSegmentCount));
    }

    private async Task RenderMissingClipsAsync(
        IReadOnlyList<ClipKey> missingClips, CancellationToken cancellationToken, Action<double>? onProgress,
        Action<string> log)
    {
        if (missingClips.Count == 0)
        {
            return;
        }

        log($"Rendering {missingClips.Count} new clips...");

        var renderedCount = 0;
        var errors = new ConcurrentQueue<Exception>();
        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2),
            CancellationToken = cancellationToken,
        };

        await Parallel.ForEachAsync(missingClips, parallelOptions, async (clip, clipCancellationToken) =>
        {
            var finalPath = Path.Combine(cacheDirectory, clip.FileName);
            var temporaryPath = Path.Combine(cacheDirectory, $"tmp_{Guid.NewGuid():N}.mkv");
            try
            {
                await FFmpeg.RunAsync(BuildClipArguments(clip, temporaryPath), clipCancellationToken);
                File.Move(temporaryPath, finalPath, overwrite: true);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                errors.Enqueue(exception);
            }
            finally
            {
                FFmpeg.TryDelete(temporaryPath);
            }

            var done = Interlocked.Increment(ref renderedCount);
            onProgress?.Invoke(done / (double)missingClips.Count);
            if (done % 10 == 0 || done == missingClips.Count)
            {
                log($"  rendered {done}/{missingClips.Count} clips");
            }
        });

        if (!errors.IsEmpty)
        {
            throw new AggregateException("Some clips failed to render.", errors);
        }
    }

    private List<string> BuildClipArguments(ClipKey clip, string outputPath)
    {
        var clipSeconds = FramesToSeconds(clip.FrameCount);
        var clipDuration = FFmpeg.Format(clipSeconds);

        // The audio must be exactly as long as the video frames. Even ~1 ms extra per clip adds up to seconds
        // over a song (and differs per track), so the audio is trimmed to an exact sample count.
        var clipSamples = (long)Math.Round(clipSeconds * AudioSampleRate, MidpointRounding.AwayFromZero);
        var exactLength = $"atrim=end_sample={clipSamples}";
        var arguments = new List<string>();
        string videoFilter;
        string audioFilter;

        if (clip.Sample is NoteSample sample)
        {
            // Input seeking + input duration: read only this note's window of the source video.
            arguments.AddRange(new[]
            {
                "-ss", FFmpeg.Format(sample.StartSeconds),
                "-t", FFmpeg.Format(sample.LengthSeconds),
                "-i", sourceVideoPath,
            });

            // The sound ends with the note; a held pause after it stays silent (afade out silences everything after it).
            var noteSeconds = FramesToSeconds(clip.NoteFrameCount);
            var fadeOutStart = FFmpeg.Format(Math.Max(0, Math.Min(noteSeconds, sample.LengthSeconds) - AudioFadeSeconds));

            // If the MIDI note is longer than the recording, freeze the last frame and pad with silence.
            videoFilter = $"[0:v]fps={sourceInfo.FpsRational},{ScaleFilter()},setsar=1,"
                + $"tpad=stop_mode=clone:stop_duration={clipDuration}";
            if (clip.HoldFrames > 0)
            {
                // Cut the picture where the note ends, then keep its last frame for the pause.
                videoFilter += $",trim=end_frame={clip.NoteFrameCount.ToString(FFmpeg.Invariant)},"
                    + $"tpad=stop_mode=clone:stop_duration={clipDuration}";
            }

            videoFilter += "[video]";

            if (sourceInfo.HasAudio)
            {
                audioFilter = $"[0:a]aresample={AudioSampleRate},aformat=channel_layouts=stereo,"
                    + $"afade=t=in:d={FFmpeg.Format(AudioFadeSeconds)},"
                    + $"afade=t=out:st={fadeOutStart}:d={FFmpeg.Format(AudioFadeSeconds)},apad,{exactLength}[audio]";
            }
            else
            {
                arguments.AddRange(new[] { "-f", "lavfi", "-i", $"anullsrc=r={AudioSampleRate}:cl=stereo" });
                audioFilter = $"[1:a]{exactLength}[audio]";
            }
        }
        else
        {
            arguments.AddRange(new[]
            {
                "-f", "lavfi", "-i", $"color=c=black:s={outputWidth}x{outputHeight}:r={sourceInfo.FpsRational}",
                "-f", "lavfi", "-i", $"anullsrc=r={AudioSampleRate}:cl=stereo",
            });
            videoFilter = "[0:v]setsar=1[video]";
            audioFilter = $"[1:a]{exactLength}[audio]";
        }

        arguments.AddRange(new[]
        {
            "-filter_complex", $"{videoFilter};{audioFilter}",
            "-map", "[video]", "-map", "[audio]",
            "-frames:v", clip.FrameCount.ToString(FFmpeg.Invariant),
            "-t", clipDuration,
            "-c:v", "libx264", "-preset", "veryfast", "-crf", "20", "-pix_fmt", "yuv420p",
            "-r", sourceInfo.FpsRational,
            // Lossless PCM audio in the intermediates keeps joins sample-exact (AAC would add gaps at every cut).
            "-c:a", "pcm_s16le", "-ar", AudioSampleRate.ToString(FFmpeg.Invariant), "-ac", "2",
            outputPath,
        });

        return arguments;
    }

    /// <summary>
    /// Scales the source to the output size. A source of another shape (e.g. a portrait phone video in a landscape
    /// tile) keeps its shape and gets black bars instead of being stretched.
    /// </summary>
    private string ScaleFilter()
    {
        var sourceAspect = sourceInfo.Width / (double)sourceInfo.Height;
        var outputAspect = outputWidth / (double)outputHeight;
        if (Math.Abs(sourceAspect / outputAspect - 1) < 0.02)
        {
            return $"scale={outputWidth}:{outputHeight}"; // same shape (up to rounding to even sizes)
        }

        return $"scale={outputWidth}:{outputHeight}:force_original_aspect_ratio=decrease:force_divisible_by=2,"
            + $"pad={outputWidth}:{outputHeight}:(ow-iw)/2:(oh-ih)/2:color=black";
    }

    private int SecondsToFrame(double seconds) =>
        (int)Math.Round(seconds * sourceInfo.FpsNumerator / sourceInfo.FpsDenominator, MidpointRounding.AwayFromZero);

    private double FramesToSeconds(int frameCount) =>
        frameCount * (double)sourceInfo.FpsDenominator / sourceInfo.FpsNumerator;

    private string ComputeSourceFingerprint()
    {
        var sourceFile = new FileInfo(sourceVideoPath);
        // Bump the clip format version whenever the way clips are rendered changes, so old cached clips are not reused.
        var fingerprint = new StringBuilder("clips-v2|")
            .Append(sourceFile.FullName).Append('|')
            .Append(sourceFile.Length).Append('|')
            .Append(sourceFile.LastWriteTimeUtc.Ticks).Append('|')
            .Append(outputWidth).Append('x').Append(outputHeight).Append('@').Append(sourceInfo.FpsRational);
        foreach (var sample in sampleLibrary.Samples)
        {
            fingerprint.Append('|').Append(sample.Pitch).Append(':')
                .Append(FFmpeg.Format(sample.StartSeconds)).Append('+').Append(FFmpeg.Format(sample.LengthSeconds));
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint.ToString()));
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }
}
