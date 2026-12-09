namespace Midi2Vidi.Video;

/// <summary>
/// "BadApplify" easter egg: lays a black-and-white silhouette video (like the "Bad Apple!!" shadow-art video) over a
/// rendered video. Wherever the silhouette is black, the colors of the rendered video are inverted; where it is white,
/// the video is unchanged. The sound of the rendered video is kept.
/// </summary>
public static class BadApplifier
{
    /// <summary>Brightness (0..255) below which a pixel of the silhouette video counts as black.</summary>
    private const int BlackThreshold = 128;

    /// <param name="inputPath">The rendered video (picture and sound).</param>
    /// <param name="maskVideoPath">
    /// The silhouette video. It is stretched to the size of the rendered video and loops if it is shorter.
    /// </param>
    /// <param name="maskStartSeconds">
    /// Where in the silhouette video to begin, so a preview shows the same part as the full video at that time.
    /// </param>
    /// <param name="onProgress">Optional: called with how far the work is (0..1).</param>
    public static async Task ApplyAsync(
        string inputPath, string maskVideoPath, string outputPath, double maskStartSeconds,
        CancellationToken cancellationToken = default, Action<double>? onProgress = null)
    {
        var info = await FFmpeg.ProbeAsync(inputPath, cancellationToken);
        var maskInfo = await FFmpeg.ProbeAsync(maskVideoPath, cancellationToken);
        var maskStart = maskInfo.DurationSeconds > 0 ? maskStartSeconds % maskInfo.DurationSeconds : 0;

        // All three inputs of maskedmerge must have the same pixel format. Planar RGB keeps the inversion a true
        // color inversion, and a gray mask converted to RGB has the same mask in every plane.
        // The mask is 255 (use the inverted picture) where the silhouette is black, 0 (keep the picture) elsewhere.
        var filter =
            $"[1:v]fps={info.FpsRational},scale={info.Width}:{info.Height},setsar=1,format=gray,"
            + $"lut=c0='if(lt(val,{BlackThreshold}),255,0)',format=gbrp[mask];"
            + "[0:v]format=gbrp,split[base][toInvert];"
            + "[toInvert]negate[inverted];"
            + "[base][inverted][mask]maskedmerge,format=yuv420p[video]";

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        await FFmpeg.RunAsync(new[]
        {
            "-i", inputPath,
            "-stream_loop", "-1", "-ss", FFmpeg.Format(maskStart), "-i", maskVideoPath,
            "-filter_complex", filter,
            "-map", "[video]", "-map", "0:a?",
            // The looped silhouette never ends, so stop with the rendered video.
            "-t", FFmpeg.Format(info.DurationSeconds),
            "-c:v", "libx264", "-preset", "veryfast", "-crf", "20",
            "-r", info.FpsRational,
            "-c:a", "copy",
            "-movflags", "+faststart",
            outputPath,
        }, cancellationToken, FFmpeg.FractionOf(info.DurationSeconds, onProgress));
    }
}
