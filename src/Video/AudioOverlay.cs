namespace Midi2Vidi.Video;

/// <summary>
/// Mixes sound-only layers (drums, hidden tracks) under a rendered video. The layers are raw stereo float PCM at
/// 48 kHz, as written by <see cref="NoteAudioMixer"/> and <see cref="DrumMixer"/>. The picture is copied, not encoded again.
/// </summary>
public static class AudioOverlay
{
    private const int SampleRate = 48_000;
    private const int Channels = 2;

    /// <param name="videoVolume">Volume factor for the video's own sound (if it has any).</param>
    /// <param name="layers">Raw audio files with their volume factor.</param>
    public static async Task AddAsync(
        string videoPath, double videoVolume, IReadOnlyList<(string RawPath, double Volume)> layers, string outputPath,
        CancellationToken cancellationToken = default, Action<double>? onProgress = null)
    {
        var videoInfo = await FFmpeg.ProbeAsync(videoPath, cancellationToken);

        var arguments = new List<string> { "-i", videoPath };
        foreach (var (rawPath, _) in layers)
        {
            arguments.AddRange(new[]
            {
                "-f", "f32le", "-ar", SampleRate.ToString(FFmpeg.Invariant), "-ac", Channels.ToString(FFmpeg.Invariant),
                "-i", rawPath,
            });
        }

        // Every input gets its volume; amix keeps them at full level (normalize=0) and a limiter catches the peaks.
        var filter = "";
        var mixInputs = "";
        if (videoInfo.HasAudio)
        {
            filter += $"[0:a]volume={FFmpeg.Format(videoVolume)}[v0];";
            mixInputs += "[v0]";
        }

        for (var index = 0; index < layers.Count; index++)
        {
            filter += $"[{index + 1}:a]volume={FFmpeg.Format(layers[index].Volume)}[l{index}];";
            mixInputs += $"[l{index}]";
        }

        var inputCount = layers.Count + (videoInfo.HasAudio ? 1 : 0);
        filter += inputCount > 1
            ? $"{mixInputs}amix=inputs={inputCount}:duration=longest:normalize=0,alimiter=limit=0.95:level=0:latency=1[audio]"
            : $"{mixInputs}alimiter=limit=0.95:level=0:latency=1[audio]";

        arguments.AddRange(new[]
        {
            "-filter_complex", filter,
            "-map", "0:v", "-map", "[audio]",
            "-c:v", "copy",
            "-c:a", "aac", "-b:a", "192k",
            "-t", FFmpeg.Format(videoInfo.DurationSeconds),
            "-movflags", "+faststart",
            outputPath,
        });

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        await FFmpeg.RunAsync(arguments, cancellationToken, FFmpeg.FractionOf(videoInfo.DurationSeconds, onProgress));
    }
}
