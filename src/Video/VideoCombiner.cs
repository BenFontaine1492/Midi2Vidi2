namespace Midi2Vidi.Video;

/// <summary>
/// Combines several rendered track videos into one split-screen video: the pictures are tiled in a grid
/// and the audio of all tracks is mixed together.
/// </summary>
public static class VideoCombiner
{
    /// <param name="volumes">Volume factor per input (1 = unchanged, 0.6 = 40% quieter), same order as the paths.</param>
    public static async Task CombineAsync(
        IReadOnlyList<string> trackVideoPaths, IReadOnlyList<double> volumes, int tileWidth, int tileHeight,
        string outputPath, CancellationToken cancellationToken = default)
    {
        var count = trackVideoPaths.Count;
        if (count < 2)
        {
            throw new ArgumentException("Combining needs at least two track videos.");
        }

        // Grid as square as possible, filled row by row (2 tracks = side by side, 3-4 = 2x2, ...).
        var columns = (int)Math.Ceiling(Math.Sqrt(count));

        var inputs = new List<string>();
        foreach (var path in trackVideoPaths)
        {
            inputs.AddRange(new[] { "-i", path });
        }

        var videoInputs = string.Concat(Enumerable.Range(0, count).Select(index => $"[{index}:v]"));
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
            await FFmpeg.RunAsync(audioArguments, cancellationToken);

            // xstack keeps showing the last frame of tracks that end earlier. The mixed sound is passed through unfiltered.
            var videoArguments = new List<string>(inputs) { "-i", mixPath };
            videoArguments.AddRange(new[]
            {
                "-filter_complex", $"{videoInputs}xstack=inputs={count}:layout={layout}:fill=black[video]",
                "-map", "[video]", "-map", $"{count}:a",
                "-c:v", "libx264", "-preset", "veryfast", "-crf", "20", "-pix_fmt", "yuv420p",
                "-c:a", "aac", "-b:a", "192k",
                "-movflags", "+faststart",
                outputPath,
            });
            await FFmpeg.RunAsync(videoArguments, cancellationToken);
        }
        finally
        {
            FFmpeg.TryDelete(mixPath);
        }
    }
}
