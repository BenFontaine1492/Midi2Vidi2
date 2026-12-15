using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Midi2Vidi.Midi;
using Midi2Vidi.Rendering;
using Midi2Vidi.Video;

namespace Midi2Vidi.Gui;

/// <summary>
/// A small local web server for the browser GUI. The GUI is a Vue app in gui-src/, built into gui/dist/
/// (`make gui`). The server only listens on 127.0.0.1.
/// </summary>
public static class GuiServer
{
    public const int DefaultPort = 5180;
    private const long MaxUploadBytes = 100 * 1024 * 1024;
    private const long MaxVideoUploadBytes = 4L * 1024 * 1024 * 1024;
    private const string RecordingsFolder = "recordings";
    private static readonly string[] VideoExtensions = { ".mp4", ".mov", ".mkv", ".webm", ".avi", ".m4v" };

    public static async Task RunAsync(string projectDirectory, int port)
    {
        var job = new RenderJob(projectDirectory);

        // Everything the render pipeline prints also goes into the log shown in the browser.
        Console.SetOut(new LineCaptureWriter(Console.Out, job.AppendLog));

        var app = BuildApp(projectDirectory, port, job);
        try
        {
            await app.StartAsync();
        }
        catch (IOException) when (port != 0)
        {
            // Port taken (e.g. a second instance): let the system pick a free one.
            await app.DisposeAsync();
            app = BuildApp(projectDirectory, 0, job);
            await app.StartAsync();
        }

        var url = app.Urls.First();
        Console.WriteLine($"Midi2Vidi2 GUI running at {url}");
        Console.WriteLine("Press Ctrl+C to stop.");
        OpenInBrowser(url);

        app.Lifetime.ApplicationStopping.Register(job.Cancel);
        await app.WaitForShutdownAsync();
        await app.DisposeAsync();
    }

    private static WebApplication BuildApp(string projectDirectory, int port, RenderJob job)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = projectDirectory });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        var app = builder.Build();

        var guiDirectory = Path.Combine(projectDirectory, "gui", "dist");
        app.MapGet("/", () => File.Exists(Path.Combine(guiDirectory, "index.html"))
            ? Results.File(Path.Combine(guiDirectory, "index.html"), "text/html; charset=utf-8")
            : Results.Content(GuiMissingPage, "text/html; charset=utf-8"));
        if (Directory.Exists(guiDirectory))
        {
            // The built scripts, styles and fonts of the GUI.
            app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(guiDirectory) });
        }

        app.MapGet("/api/files", () => Results.Ok(new { midiFiles = ListMidiFiles(projectDirectory) }));

        app.MapGet("/api/midi", (string path, bool? includeDrums) => Guarded(() =>
        {
            var fullPath = ResolveProjectFile(path, projectDirectory);
            var drums = includeDrums ?? false;
            var song = MidiSong.Load(fullPath, drums);
            var body = new
            {
                path,
                initialBpm = song.TempoMap.InitialBpm,
                tempoChanges = song.TempoMap.TempoChangeCount,
                tracks = song.Tracks.Select(track =>
                {
                    // Extracted once with drums; the drum count and the shown notes are both taken from it.
                    var allNotes = song.Extractor.ExtractNotes(track.TrackIndex, includeDrums: true);
                    return new
                    {
                        index = track.TrackIndex,
                        name = track.Name,
                        noteCount = track.NoteCount,
                        range = track.NoteCount > 0
                            ? $"{NoteNames.ToName(track.LowestPitch)}..{NoteNames.ToName(track.HighestPitch)}"
                            : "",
                        channels = track.Channels,
                        // General MIDI instrument (0..127) or null: names unnamed tracks and picks their preset.
                        program = song.Extractor.FirstProgram(track.TrackIndex),
                        // Counted even when drums are switched off, so the GUI can mark drum tracks either way.
                        drumNotes = allNotes.Count(DrumMixer.IsDrum),
                        // [start, end, pitch] per note, in seconds of the original tempo.
                        notes = allNotes
                            .Where(note => drums || note.Channel != NoteExtractor.DrumChannel)
                            .Select(note => new[] { Math.Round(note.StartSeconds, 4), Math.Round(note.EndSeconds, 4), note.Pitch }),
                    };
                }),
            };

            // Serialized up front so the response has a Content-Length: the GUI shows a download progress bar,
            // which matters for files with millions of notes (tens of MB of JSON).
            var json = JsonSerializer.SerializeToUtf8Bytes(body, JsonSerializerOptions.Web);
            return Results.Bytes(json, "application/json; charset=utf-8");
        }));

        app.MapPost("/api/upload", async (HttpContext context, string name) =>
        {
            var request = context.Request;
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } sizeLimit)
            {
                // Kestrel's default limit (~30 MB) is below MaxUploadBytes.
                sizeLimit.MaxRequestBodySize = MaxUploadBytes;
            }

            var fileName = SanitizeFileName(Path.GetFileNameWithoutExtension(name)) + ".mid";
            var targetPath = Path.Combine(projectDirectory, "midiFiles", fileName);
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);

            using (var memory = new MemoryStream())
            {
                await request.Body.CopyToAsync(memory);
                if (memory.Length == 0 || memory.Length > MaxUploadBytes)
                {
                    return Results.BadRequest(new { error = "The file is empty or larger than 100 MB." });
                }

                await File.WriteAllBytesAsync(targetPath, memory.ToArray());
            }

            return Guarded(() =>
            {
                try
                {
                    MidiSong.Load(targetPath, includeDrums: false);
                }
                catch
                {
                    File.Delete(targetPath);
                    throw new InvalidDataException($"'{name}' is not a readable MIDI file.");
                }

                return Results.Ok(new { path = $"midiFiles/{fileName}" });
            });
        });

        app.MapGet("/api/recordings", () => Results.Ok(new { videos = ListVideoFiles(projectDirectory) }));

        // Uploads an instrument recording into recordings/. Large files are streamed straight to disk.
        app.MapPost("/api/upload-video", async (HttpContext context, string name) =>
        {
            var extension = Path.GetExtension(name).ToLowerInvariant();
            if (!VideoExtensions.Contains(extension))
            {
                return Results.BadRequest(new { error = $"Unsupported video type '{extension}' (use {string.Join(", ", VideoExtensions)})." });
            }

            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } sizeLimit)
            {
                sizeLimit.MaxRequestBodySize = MaxVideoUploadBytes;
            }

            var fileName = SanitizeFileName(Path.GetFileNameWithoutExtension(name)) + extension;
            var directory = Path.Combine(projectDirectory, RecordingsFolder);
            Directory.CreateDirectory(directory);
            var targetPath = Path.Combine(directory, fileName);
            var temporaryPath = Path.Combine(directory, $"upload_{Guid.NewGuid():N}.tmp");
            try
            {
                await using (var file = File.Create(temporaryPath))
                {
                    await context.Request.Body.CopyToAsync(file, context.RequestAborted);
                    if (file.Length == 0)
                    {
                        return Results.BadRequest(new { error = "The file is empty." });
                    }
                }

                await FFmpeg.EnsureInstalledAsync();
                MediaInfo info;
                try
                {
                    info = await FFmpeg.ProbeAsync(temporaryPath, context.RequestAborted);
                }
                catch (Exception)
                {
                    return Results.BadRequest(new { error = $"'{name}' is not a readable video." });
                }

                File.Move(temporaryPath, targetPath, overwrite: true);
                return Results.Ok(new
                {
                    path = $"{RecordingsFolder}/{fileName}",
                    durationSeconds = info.DurationSeconds,
                    hasAudio = info.HasAudio,
                });
            }
            catch (BadHttpRequestException exception)
            {
                return Results.BadRequest(new { error = exception.Message });
            }
            finally
            {
                FFmpeg.TryDelete(temporaryPath);
            }
        });

        // Streams a recording from the project folder to the player in the GUI.
        app.MapGet("/api/recording", (string path) => Guarded(() =>
        {
            var fullPath = ResolveProjectFile(path, projectDirectory);
            var contentType = Path.GetExtension(fullPath).ToLowerInvariant() switch
            {
                ".webm" => "video/webm",
                ".mov" => "video/quicktime",
                ".mkv" => "video/x-matroska",
                _ => "video/mp4",
            };
            return Results.File(fullPath, contentType, enableRangeProcessing: true);
        }));

        // The sound of a recording as 16-bit samples: by default mono at a low rate, for drawing its waveform in the
        // GUI; rate and channels ask for better sound (interleaved).
        app.MapGet("/api/recording-audio", async (string path, int? rate, int? channels, CancellationToken cancellationToken) =>
        {
            try
            {
                var fullPath = ResolveProjectFile(path, projectDirectory);
                var file = await RecordingAudioAsync(
                    fullPath, projectDirectory, Math.Clamp(rate ?? WaveformSampleRate, 8000, 48_000),
                    Math.Clamp(channels ?? 1, 1, 2), cancellationToken);
                return file is null
                    ? Results.BadRequest(new { error = "The video has no audio track." })
                    : Results.File(file, "application/octet-stream");
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return Results.BadRequest(new { error = exception.Message });
            }
        });

        app.MapGet("/api/timestamps", (string path) => Guarded(() =>
        {
            var fullPath = ResolveTimestampsPath(path, projectDirectory);
            var text = File.Exists(fullPath) ? File.ReadAllText(fullPath) : "";
            return Results.Ok(new { path, text, exists = File.Exists(fullPath) });
        }));

        app.MapPost("/api/timestamps", (TimestampsRequest request) => Guarded(() =>
        {
            var fullPath = ResolveTimestampsPath(request.Path, projectDirectory);
            var timestamps = NoteSampleLibrary.ParseTimestamps(request.Text ?? "");
            if (timestamps.Count == 0)
            {
                throw new ArgumentException("Enter at least one timestamp.");
            }

            for (var index = 1; index < timestamps.Count; index++)
            {
                if (timestamps[index] <= timestamps[index - 1])
                {
                    throw new ArgumentException(
                        $"Timestamp #{index + 1} ({timestamps[index]}s) must be later than #{index} ({timestamps[index - 1]}s).");
                }
            }

            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllText(fullPath, request.Text);
            return Results.Ok(new { path = request.Path, count = timestamps.Count });
        }));

        // Finds the start of every note in a recording of the instrument played note by note, a semitone apart.
        app.MapPost("/api/detect-timestamps", async (DetectRequest request, CancellationToken cancellationToken) =>
        {
            try
            {
                var fullPath = ResolveProjectFile(request.VideoPath, projectDirectory);
                await FFmpeg.EnsureInstalledAsync();
                var info = await FFmpeg.ProbeAsync(fullPath, cancellationToken);
                if (!info.HasAudio)
                {
                    return Results.BadRequest(new { error = "The video has no audio track, so no notes can be detected." });
                }

                var result = await NoteDetector.DetectAsync(fullPath, request.Sensitivity, cancellationToken);
                return Results.Ok(new
                {
                    text = result.ToTimestampsText(request.VideoPath),
                    basePitch = result.BasePitch,
                    found = result.FoundCount,
                    missing = result.MissingCount,
                    warnings = result.Warnings,
                });
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return Results.BadRequest(new { error = exception.Message });
            }
        });

        app.MapPost("/api/render", (RenderRequest request) =>
            job.TryStart(request)
                ? Results.Accepted()
                : Results.Conflict(new { error = "A render is already running." }));

        app.MapGet("/api/status", () => Results.Ok(job.Snapshot()));

        app.MapPost("/api/cancel", () =>
        {
            job.Cancel();
            return Results.Ok();
        });

        app.MapGet("/api/video/{kind}", (string kind) =>
            job.GetVideoPath(kind) is string path
                ? Results.File(path, "video/mp4", enableRangeProcessing: true)
                : Results.NotFound());

        // Finished videos in output/, newest first, for the Output page.
        app.MapGet("/api/outputs", () =>
        {
            var directory = Path.Combine(projectDirectory, "output");
            var files = Directory.Exists(directory)
                ? new DirectoryInfo(directory).EnumerateFiles("*.mp4")
                    .OrderByDescending(file => file.LastWriteTimeUtc)
                    .Select(file => new { name = file.Name, bytes = file.Length, modified = file.LastWriteTimeUtc })
                    .ToList<object>()
                : new List<object>();
            return Results.Ok(new { files });
        });

        app.MapGet("/api/output-file", (string name) =>
        {
            // Only a plain file name: nothing outside output/ can be read.
            if (name != Path.GetFileName(name) || !name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest(new { error = "Invalid file name." });
            }

            var path = Path.Combine(projectDirectory, "output", name);
            return File.Exists(path) ? Results.File(path, "video/mp4", enableRangeProcessing: true) : Results.NotFound();
        });

        app.MapPost("/api/open-output-folder", () =>
        {
            var folder = job.OutputFolder;
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
            return Results.Ok();
        });

        return app;
    }

    /// <summary>Sample rate of /api/recording-audio: 0.125 ms per sample is plenty to place a note start.</summary>
    public const int WaveformSampleRate = 8000;

    /// <summary>
    /// Extracts the sound of a video once as s16le, cached in .cache/waveforms/ by path, size, date and format, so a
    /// changed file is read again. Null if it has no sound.
    /// </summary>
    private static async Task<string?> RecordingAudioAsync(
        string videoPath, string projectDirectory, int sampleRate, int channels, CancellationToken cancellationToken)
    {
        var info = new FileInfo(videoPath);
        // The waveform format keeps its old key, so existing caches stay valid.
        var format = channels == 1 ? $"{sampleRate}" : $"{sampleRate}x{channels}";
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes($"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{format}")))[..24];
        var directory = Path.Combine(projectDirectory, ".cache", "waveforms");
        var cached = Path.Combine(directory, key + ".s16");
        if (File.Exists(cached)) return cached;

        await FFmpeg.EnsureInstalledAsync();
        var media = await FFmpeg.ProbeAsync(videoPath, cancellationToken);
        if (!media.HasAudio) return null;

        Directory.CreateDirectory(directory);
        var temporary = cached + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await FFmpeg.RunAsync(new[]
            {
                "-i", videoPath, "-vn", "-ac", channels.ToString(FFmpeg.Invariant), "-ar", sampleRate.ToString(FFmpeg.Invariant),
                "-f", "s16le", temporary,
            }, cancellationToken);
            File.Move(temporary, cached, overwrite: true);
        }
        finally
        {
            FFmpeg.TryDelete(temporary);
        }
        return cached;
    }

    private const string GuiMissingPage = """
        <!doctype html><html lang="en"><meta charset="utf-8"><title>Midi2Vidi2</title>
        <body style="font-family: system-ui, sans-serif; background: #111214; color: #e6e6e3; padding: 40px">
        <h1>The GUI is not built yet</h1>
        <p>Stop the app (Ctrl+C), then run <code>make startup</code>, or build the GUI once with
        <code>make gui</code> (or <code>npm install</code> and <code>npm run build</code> in <code>gui-src</code>).</p>
        </body></html>
        """;

    private static IResult Guarded(Func<IResult> action)
    {
        try
        {
            return action();
        }
        catch (Exception exception)
        {
            return Results.BadRequest(new { error = exception.Message });
        }
    }

    private static List<string> ListMidiFiles(string projectDirectory)
    {
        var files = new List<string>();
        foreach (var folder in new[] { "midiFiles", "assets" })
        {
            var directory = Path.Combine(projectDirectory, folder);
            if (!Directory.Exists(directory))
            {
                continue;
            }

            files.AddRange(Directory.EnumerateFiles(directory)
                .Where(file => file.EndsWith(".mid", StringComparison.OrdinalIgnoreCase)
                               || file.EndsWith(".midi", StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.OrdinalIgnoreCase)
                .Select(file => $"{folder}/{Path.GetFileName(file)}"));
        }

        return files;
    }

    private static List<string> ListVideoFiles(string projectDirectory)
    {
        var files = new List<string>();
        foreach (var folder in new[] { RecordingsFolder, "assets" })
        {
            var directory = Path.Combine(projectDirectory, folder);
            if (Directory.Exists(directory))
            {
                files.AddRange(Directory.EnumerateFiles(directory)
                    .Where(file => VideoExtensions.Contains(Path.GetExtension(file).ToLowerInvariant()))
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .Select(file => $"{folder}/{Path.GetFileName(file)}"));
            }
        }

        return files;
    }

    /// <summary>A timestamps file inside the project folder; it may not exist yet. Only .txt files can be written.</summary>
    private static string ResolveTimestampsPath(string path, string projectDirectory)
    {
        var fullPath = ResolveProjectPath(path, projectDirectory);
        if (!fullPath.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The timestamps file must be a .txt file.");
        }

        return fullPath;
    }

    /// <summary>Only paths inside the project folder can be used from the browser.</summary>
    private static string ResolveProjectPath(string path, string projectDirectory)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("No file name given.");
        }

        var fullPath = Path.GetFullPath(path.Trim(), projectDirectory);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectDirectory)) + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"'{path}' is outside the project folder.");
        }

        return fullPath;
    }

    /// <summary>Only files inside the project folder can be opened from the browser.</summary>
    public static string ResolveProjectFile(string path, string projectDirectory)
    {
        var fullPath = ResolveProjectPath(path, projectDirectory);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException($"File not found: {path}");
        }

        return fullPath;
    }

    /// <summary>Keeps letters, digits, '-' and '_' so the name is easy to type in a terminal.</summary>
    public static string SanitizeFileName(string name)
    {
        var cleaned = Regex.Replace(name, "[^A-Za-z0-9_-]+", "_").Trim('_');
        return cleaned.Length > 0 ? cleaned : "song";
    }

    private static void OpenInBrowser(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception)
        {
            Console.WriteLine("Open the address above in your browser.");
        }
    }
}

/// <summary>Automatic note detection in a recording; sensitivity 0..1 (0.5 = normal).</summary>
public sealed record DetectRequest(string VideoPath, double Sensitivity = 0.5);

/// <summary>New content of a timestamps file, edited in the GUI.</summary>
public sealed record TimestampsRequest(string Path, string? Text);

/// <summary>Per-track choices from the GUI. Without a video and timestamps the track uses the request's recording.</summary>
public sealed record TrackRequest(
    int Index,
    int Transpose = 0,
    double Volume = 1,
    string? Exclude = null,
    double Attack = 0,
    double Decay = 0,
    double Sustain = 1,
    double Release = 0,
    bool LoopHeldNotes = false,
    bool HidePicture = false,
    string? VideoPath = null,
    string? TimestampsPath = null,
    int? BasePitch = null);

/// <summary>A render started from the GUI: either a 15 second preview or the full video.</summary>
public sealed record RenderRequest(
    string MidiPath,
    List<TrackRequest> Tracks,
    bool Preview,
    double PreviewStart = 0,
    int Transpose = 0,
    double SampleOffset = 0,
    double BpmOffset = 0,
    bool IncludeDrums = true,
    string? OutputName = null,
    string? VideoPath = null,
    string? TimestampsPath = null,
    int? BasePitch = null,
    bool Chords = false,
    bool BalanceChords = false,
    double PreviewLength = 10,
    bool HoldLastFrame = false,
    bool BadApplify = false,
    string? BadAppleVideoPath = null,
    int MaxSplitScreenHeight = 1080,
    int PreviewHeight = 240)
{
    public RenderSettings ToSettings(string projectDirectory, string? previewOutputPath)
    {
        var settings = new RenderSettings
        {
            MidiPath = GuiServer.ResolveProjectFile(MidiPath, projectDirectory),
            Transpose = Transpose,
            SampleOffsetSeconds = SampleOffset,
            BpmOffset = BpmOffset,
            IncludeDrums = IncludeDrums,
            ChordMode = Chords,
            BalanceChordVolume = BalanceChords,
            HoldLastFrame = HoldLastFrame,
            BadApplify = BadApplify,
            MaxSplitScreenHeight = Math.Max(0, MaxSplitScreenHeight),
        };

        if (!string.IsNullOrWhiteSpace(BadAppleVideoPath))
        {
            settings.BadAppleVideoPath = BadAppleVideoPath.Trim();
        }

        if (!string.IsNullOrWhiteSpace(VideoPath))
        {
            settings.VideoPath = VideoPath.Trim();
        }

        if (!string.IsNullOrWhiteSpace(TimestampsPath))
        {
            settings.TimestampsPath = TimestampsPath.Trim();
        }

        if (BasePitch is int basePitch)
        {
            settings.BasePitch = basePitch;
        }

        foreach (var track in Tracks)
        {
            settings.TrackIndices.Add(track.Index);
            if (track.Transpose != 0)
            {
                settings.TrackTransposes[track.Index] = track.Transpose;
            }

            if (track.Volume != 1)
            {
                settings.TrackVolumes[track.Index] = track.Volume;
            }

            if (track.HidePicture)
            {
                settings.HiddenTracks.Add(track.Index);
            }

            if (track.LoopHeldNotes)
            {
                settings.LoopedTracks.Add(track.Index);
            }

            if (!string.IsNullOrWhiteSpace(track.VideoPath) && !string.IsNullOrWhiteSpace(track.TimestampsPath))
            {
                settings.TrackRecordings[track.Index] = new RecordingSource(
                    track.VideoPath.Trim(), track.TimestampsPath.Trim(), track.BasePitch ?? settings.BasePitch);
            }

            settings.TrackEnvelopes[track.Index] =
                new AdsrEnvelope(track.Attack, track.Decay, track.Sustain, track.Release).Validated();

            foreach (var note in (track.Exclude ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                settings.ExcludedNotes.Add(NoteExclusion.Parse(track.Index, note));
            }
        }

        if (Preview)
        {
            settings.PreviewStartSeconds = PreviewStart;
            settings.PreviewLengthSeconds = Math.Clamp(PreviewLength, 1, 600);
            settings.PreviewHeight = Math.Max(0, PreviewHeight);
            settings.OutputPath = previewOutputPath;
        }
        else if (!string.IsNullOrWhiteSpace(OutputName))
        {
            var name = GuiServer.SanitizeFileName(Path.GetFileNameWithoutExtension(OutputName.Trim()));
            settings.OutputPath = Path.Combine(projectDirectory, "output", name + ".mp4");
        }

        return settings;
    }
}

/// <summary>Runs one render at a time in the background and keeps its log for the browser.</summary>
internal sealed class RenderJob
{
    private readonly object gate = new();
    private readonly string projectDirectory;
    private readonly List<string> log = new();
    private CancellationTokenSource? cancellation;
    private RenderProgress? progress;
    private string state = "idle";
    private string? mode;
    private int version;
    private string? previewPath;
    private string? fullPath;

    public RenderJob(string projectDirectory)
    {
        this.projectDirectory = projectDirectory;
    }

    private string PreviewDirectory => Path.Combine(projectDirectory, ".cache", "preview");

    public string OutputFolder
    {
        get
        {
            lock (gate)
            {
                return fullPath is not null ? Path.GetDirectoryName(fullPath)! : Path.Combine(projectDirectory, "output");
            }
        }
    }

    public void AppendLog(string line)
    {
        lock (gate)
        {
            if (log.Count < 5000)
            {
                log.Add(line);
            }
        }
    }

    public bool TryStart(RenderRequest request)
    {
        CancellationToken token;
        RenderProgress runProgress;
        lock (gate)
        {
            if (state == "running")
            {
                return false;
            }

            state = "running";
            mode = request.Preview ? "preview" : "full";
            log.Clear();
            cancellation = new CancellationTokenSource();
            token = cancellation.Token;
            progress = runProgress = new RenderProgress();
        }

        _ = Task.Run(() => RunAsync(request, runProgress, token));
        return true;
    }

    public void Cancel()
    {
        lock (gate)
        {
            cancellation?.Cancel();
        }
    }

    public object Snapshot()
    {
        lock (gate)
        {
            return new
            {
                state,
                mode,
                version,
                log = log.ToArray(),
                progress = progress?.Snapshot(),
                hasPreview = previewPath is not null,
                fullOutputPath = fullPath,
            };
        }
    }

    public string? GetVideoPath(string kind)
    {
        lock (gate)
        {
            var path = kind switch
            {
                "preview" => previewPath,
                "full" => fullPath,
                _ => null,
            };
            return path is not null && File.Exists(path) ? path : null;
        }
    }

    private async Task RunAsync(RenderRequest request, RenderProgress runProgress, CancellationToken token)
    {
        string finalState;
        string? outputPath = null;
        try
        {
            string? previewTarget = null;
            if (request.Preview)
            {
                // Each preview gets a new file name, so a video the browser still holds open never blocks the next one.
                Directory.CreateDirectory(PreviewDirectory);
                foreach (var oldPreview in Directory.EnumerateFiles(PreviewDirectory, "preview_*.mp4"))
                {
                    FFmpeg.TryDelete(oldPreview);
                }

                previewTarget = Path.Combine(PreviewDirectory, $"preview_{DateTime.Now:yyyyMMdd_HHmmss_fff}.mp4");
            }

            var settings = request.ToSettings(projectDirectory, previewTarget);
            outputPath = await RenderPipeline.RenderAsync(settings, projectDirectory, token, runProgress);
            finalState = "done";
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            Console.WriteLine("Cancelled.");
            finalState = "cancelled";
        }
        catch (Exception exception)
        {
            foreach (var line in RenderPipeline.DescribeError(exception))
            {
                Console.WriteLine(line);
            }

            finalState = "failed";
        }

        lock (gate)
        {
            state = finalState;
            if (finalState == "done")
            {
                version++;
                if (mode == "preview")
                {
                    previewPath = outputPath;
                }
                else
                {
                    fullPath = outputPath;
                }
            }

            cancellation?.Dispose();
            cancellation = null;
        }
    }
}

/// <summary>Passes console output through and reports every finished line.</summary>
internal sealed class LineCaptureWriter : TextWriter
{
    private readonly TextWriter inner;
    private readonly Action<string> onLine;
    private readonly StringBuilder currentLine = new();

    public LineCaptureWriter(TextWriter inner, Action<string> onLine)
    {
        this.inner = inner;
        this.onLine = onLine;
    }

    public override Encoding Encoding => inner.Encoding;

    public override void Write(char value)
    {
        inner.Write(value);
        Capture(value);
    }

    public override void Write(string? value)
    {
        if (value is null)
        {
            return;
        }

        inner.Write(value);
        foreach (var character in value)
        {
            Capture(character);
        }
    }

    public override void Flush() => inner.Flush();

    private void Capture(char character)
    {
        if (character == '\n')
        {
            onLine(currentLine.ToString());
            currentLine.Clear();
        }
        else if (character != '\r')
        {
            currentLine.Append(character);
        }
    }
}
