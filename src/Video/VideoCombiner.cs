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

        var arguments = new List<string>();
        foreach (var path in trackVideoPaths)
        {
            arguments.AddRange(new[] { "-i", path });
        }

        var videoInputs = string.Concat(Enumerable.Range(0, count).Select(index => $"[{index}:v]"));
        var volumeFilters = string.Concat(Enumerable.Range(0, count)
            .Select(index => $"[{index}:a]volume={FFmpeg.Format(volumes[index])}[a{index}];"));
        var audioInputs = string.Concat(Enumerable.Range(0, count).Select(index => $"[a{index}]"));
        var layout = string.Join("|", Enumerable.Range(0, count)
            .Select(index => $"{index % columns * tileWidth}_{index / columns * tileHeight}"));

        // xstack keeps showing the last frame of tracks that end earlier; amix runs until the longest track ends.
        // The mix keeps every track at full volume and a limiter catches peaks where tracks add up.
        var filter =
            $"{videoInputs}xstack=inputs={count}:layout={layout}:fill=black[video];"
            + volumeFilters
            + $"{audioInputs}amix=inputs={count}:duration=longest:normalize=0,alimiter=limit=0.95:level=0[audio]";

        arguments.AddRange(new[]
        {
            "-filter_complex", filter,
            "-map", "[video]", "-map", "[audio]",
            "-c:v", "libx264", "-preset", "veryfast", "-crf", "20", "-pix_fmt", "yuv420p",
            "-c:a", "aac", "-b:a", "192k",
            "-movflags", "+faststart",
            outputPath,
        });

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        await FFmpeg.RunAsync(arguments, cancellationToken);
    }
}
