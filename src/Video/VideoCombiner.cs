namespace Midi2Vidi.Video;

/// <summary>
/// Combines several rendered track videos into one split-screen video: the pictures are tiled in a grid
/// and the audio of all tracks is mixed together.
/// </summary>
public static class VideoCombiner
{
    /// <summary>Share of <c>onProgress</c> that mixing the sound takes; encoding the picture takes the rest.</summary>
    private const double AudioShare = 0.1;

    /// <summary>Grid as square as possible, filled row by row (2 tracks = side by side, 3-4 = 2x2, ...).</summary>
    public static (int Columns, int Rows) GridSize(int count)
    {
        var columns = (int)Math.Ceiling(Math.Sqrt(Math.Max(1, count)));
        var rows = (int)Math.Ceiling(count / (double)columns);
        return (columns, Math.Max(1, rows));
    }

    /// <summary>
    /// The tile size (never larger than the given one) at which a grid of <paramref name="count"/> tiles fits into a
    /// 16:9 box <paramref name="maxHeight"/> pixels high. 0 = no limit.
    /// </summary>
    public static (int Width, int Height) FitTile(int count, int tileWidth, int tileHeight, int maxHeight)
    {
        if (maxHeight <= 0)
        {
            return (tileWidth, tileHeight);
        }

        var (columns, rows) = GridSize(count);
        var maxWidth = maxHeight * 16 / 9;
        var scale = Math.Min(1.0, Math.Min(
            maxWidth / (double)(columns * tileWidth), maxHeight / (double)(rows * tileHeight)));
        // yuv420p needs even sizes.
        return (Math.Max(2, (int)(tileWidth * scale) / 2 * 2), Math.Max(2, (int)(tileHeight * scale) / 2 * 2));
    }

    /// <param name="volumes">Volume factor per input (1 = unchanged, 0.6 = 40% quieter), same order as the paths.</param>
    /// <param name="durationSeconds">Length of the longest input; only used for <paramref name="onProgress"/>.</param>
    /// <param name="onProgress">Optional: called with how far the work is (0..1).</param>
    /// <param name="maxHeight">
    /// The whole video must fit into a 16:9 box this many pixels high (1080 = 1920x1080); the tiles are scaled down
    /// to fit. 0 = no limit: every tile keeps the size of the track videos.
    /// </param>
    /// <param name="frameRate">
    /// Brings every tile to this frame rate (e.g. "30/1"), for track videos from recordings with different frame
    /// rates. Null = the track videos already share one.
    /// </param>
    public static async Task CombineAsync(
        IReadOnlyList<string> trackVideoPaths, IReadOnlyList<double> volumes, int tileWidth, int tileHeight,
        string outputPath, CancellationToken cancellationToken = default,
        double durationSeconds = 0, Action<double>? onProgress = null, int maxHeight = 0, string? frameRate = null)
    {
        var count = trackVideoPaths.Count;
        if (count < 2)
        {
            throw new ArgumentException("Combining needs at least two track videos.");
        }

        var (columns, rows) = GridSize(count);

        // Many full-size tiles make a huge video (53 tracks of 640x480 = 5120x3360) that is slow to encode and that
        // many players cannot play. Scale the tiles down so the whole grid fits the limit.
        var sourceTileWidth = tileWidth;
        var sourceTileHeight = tileHeight;
        (tileWidth, tileHeight) = FitTile(count, tileWidth, tileHeight, maxHeight);

        var scaled = tileWidth != sourceTileWidth || tileHeight != sourceTileHeight;
        Console.WriteLine($"Split screen: {columns}x{rows} tiles of {tileWidth}x{tileHeight} = "
            + $"{columns * tileWidth}x{rows * tileHeight}"
            + (scaled ? $" (tiles scaled down from {sourceTileWidth}x{sourceTileHeight})" : ""));

        var inputs = new List<string>();
        foreach (var path in trackVideoPaths)
        {
            inputs.AddRange(new[] { "-i", path });
        }

        // xstack stops the whole picture as soon as its shortest input ends (and padding the inputs with tpad made
        // ffmpeg hang there), so every track video must already last until the end of the song: the render
        // pipeline pads them with a pause. Each tile is scaled first, so the big full-size grid is never built.
        var tileFilterChain = string.Join(",", new[]
        {
            frameRate is null ? null : $"fps={frameRate}",
            scaled ? $"scale={tileWidth}:{tileHeight}:flags=area,setsar=1" : null,
        }.Where(filter => filter is not null));
        var filtered = tileFilterChain.Length > 0;
        var tileFilters = filtered
            ? string.Concat(Enumerable.Range(0, count).Select(index => $"[{index}:v]{tileFilterChain}[v{index}];"))
            : "";
        var videoInputs = string.Concat(Enumerable.Range(0, count).Select(index => filtered ? $"[v{index}]" : $"[{index}:v]"));
        var volumeFilters = string.Concat(Enumerable.Range(0, count)
            .Select(index => $"[{index}:a]volume={FFmpeg.Format(volumes[index])}[a{index}];"));
        var audioInputs = string.Concat(Enumerable.Range(0, count).Select(index => $"[a{index}]"));
        var layout = string.Join("|", Enumerable.Range(0, count)
            .Select(index => $"{index % columns * tileWidth}_{index / columns * tileHeight}"));

        // The sound and the picture are made in two separate ffmpeg runs. In one run (xstack and amix in the same
        // filter graph), ffmpeg randomly dropped tens to hundreds of milliseconds at the start of some tracks' audio,
        // a different amount on every run: the tracks went out of sync with each other and with the drums.
        var mixPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outputPath))!, $"mix_{Guid.NewGuid():N}.wav");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        try
        {
            // amix runs until the longest track ends and keeps every track at full volume; a limiter catches peaks
            // where tracks add up (latency=1: without it the limiter delays the sound by its 5 ms look-ahead).
            var audioArguments = new List<string>(inputs)
            {
                "-filter_complex",
                volumeFilters + $"{audioInputs}amix=inputs={count}:duration=longest:normalize=0,"
                    + "alimiter=limit=0.95:level=0:latency=1[audio]",
                "-map", "[audio]",
                "-c:a", "pcm_f32le",
                mixPath,
            };
            await FFmpeg.RunAsync(audioArguments, cancellationToken,
                FFmpeg.FractionOf(durationSeconds, onProgress is null ? null : fraction => onProgress(fraction * AudioShare)));

            // The mix lasts as long as the longest track, so it sets the length of the video.
            var videoLength = await FFmpeg.ProbeDurationAsync(mixPath, cancellationToken);

            // The mixed sound is passed through unfiltered.
            var videoArguments = new List<string>(inputs) { "-i", mixPath };
            videoArguments.AddRange(new[]
            {
                "-filter_complex", $"{tileFilters}{videoInputs}xstack=inputs={count}:layout={layout}:fill=black[video]",
                "-map", "[video]", "-map", $"{count}:a",
                "-t", FFmpeg.Format(videoLength),
                // superfast: noticeably quicker than veryfast on this big picture, files slightly larger, same look.
                "-c:v", "libx264", "-preset", "superfast", "-crf", "20", "-pix_fmt", "yuv420p",
                "-c:a", "aac", "-b:a", "192k",
                "-movflags", "+faststart",
                outputPath,
            });
            await FFmpeg.RunAsync(videoArguments, cancellationToken, FFmpeg.FractionOf(videoLength,
                onProgress is null ? null : fraction => onProgress(AudioShare + (1 - AudioShare) * fraction)));
        }
        finally
        {
            FFmpeg.TryDelete(mixPath);
        }
    }
}
