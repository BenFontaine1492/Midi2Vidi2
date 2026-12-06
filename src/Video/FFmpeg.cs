using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Midi2Vidi.Video;

/// <summary>Basic facts about a media file, read with ffprobe.</summary>
public sealed record MediaInfo(
    double DurationSeconds,
    int FpsNumerator,
    int FpsDenominator,
    int Width,
    int Height,
    bool HasAudio)
{
    public double Fps => FpsNumerator / (double)FpsDenominator;

    /// <summary>Frame rate as an exact rational string, e.g. "30000/1001", for ffmpeg arguments.</summary>
    public string FpsRational => $"{FpsNumerator}/{FpsDenominator}";
}

/// <summary>Thin wrapper that runs the ffmpeg / ffprobe executables (see <c>ResolveTool</c> for where they are looked up).</summary>
public static class FFmpeg
{
    public static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static string Format(double value) => value.ToString("0.######", Invariant);

    /// <summary>Deletes a file if possible. A file still held open (e.g. by a just-killed ffmpeg) is left behind.</summary>
    public static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    public static async Task RunAsync(IEnumerable<string> arguments, CancellationToken cancellationToken = default)
    {
        var allArguments = new List<string> { "-hide_banner", "-nostdin", "-y", "-v", "error" };
        allArguments.AddRange(arguments);
        await RunProcessAsync("ffmpeg", allArguments, cancellationToken);
    }

    public static async Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellationToken = default)
    {
        var json = await RunProcessAsync("ffprobe", new[]
        {
            "-v", "error",
            "-show_entries", "format=duration:stream=codec_type,width,height,avg_frame_rate,r_frame_rate",
            "-of", "json",
            path,
        }, cancellationToken);

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        var durationSeconds = double.Parse(root.GetProperty("format").GetProperty("duration").GetString()!, Invariant);

        JsonElement? videoStream = null;
        var hasAudio = false;
        foreach (var stream in root.GetProperty("streams").EnumerateArray())
        {
            var codecType = stream.GetProperty("codec_type").GetString();
            if (codecType == "video" && videoStream is null)
            {
                videoStream = stream;
            }
            else if (codecType == "audio")
            {
                hasAudio = true;
            }
        }

        if (videoStream is not JsonElement video)
        {
            throw new InvalidOperationException($"No video stream found in {path}");
        }

        var (fpsNumerator, fpsDenominator) = ParseRational(video.GetProperty("avg_frame_rate").GetString());
        if (fpsNumerator == 0)
        {
            (fpsNumerator, fpsDenominator) = ParseRational(video.GetProperty("r_frame_rate").GetString());
        }

        return new MediaInfo(
            durationSeconds,
            fpsNumerator,
            fpsDenominator,
            video.GetProperty("width").GetInt32(),
            video.GetProperty("height").GetInt32(),
            hasAudio);
    }

    /// <summary>Fails early with a helpful message if ffmpeg/ffprobe are not installed.</summary>
    public static async Task EnsureInstalledAsync()
    {
        foreach (var tool in new[] { "ffmpeg", "ffprobe" })
        {
            try
            {
                await RunProcessAsync(tool, new[] { "-version" }, CancellationToken.None);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                throw new InvalidOperationException(
                    $"'{tool}' was not found. Install FFmpeg (e.g. 'winget install Gyan.FFmpeg'), "
                    + "put ffmpeg/ffprobe into the repo's 'tools/ffmpeg' folder, or set FFMPEG_DIR to the folder containing them.");
            }
        }
    }

    private static readonly Dictionary<string, string> ResolvedTools = new();

    /// <summary>
    /// Finds the full path of ffmpeg/ffprobe without depending on the terminal's (possibly stale) PATH.
    /// Search order: FFMPEG_DIR, a local tools/ffmpeg folder, the current PATH, the PATH saved in the
    /// registry (Windows), and the winget package folder (Windows). Falls back to the bare name.
    /// </summary>
    private static string ResolveTool(string tool)
    {
        lock (ResolvedTools)
        {
            if (ResolvedTools.TryGetValue(tool, out var cached))
            {
                return cached;
            }

            var fileName = OperatingSystem.IsWindows() ? tool + ".exe" : tool;
            var resolved = CandidateDirectories()
                .Select(directory => Path.Combine(directory, fileName))
                .FirstOrDefault(File.Exists) ?? tool;
            ResolvedTools[tool] = resolved;
            return resolved;
        }
    }

    private static IEnumerable<string> CandidateDirectories()
    {
        var overrideDirectory = Environment.GetEnvironmentVariable("FFMPEG_DIR");
        if (!string.IsNullOrWhiteSpace(overrideDirectory))
        {
            yield return overrideDirectory;
            yield return Path.Combine(overrideDirectory, "bin");
        }

        // A local copy in <repo>/tools/ffmpeg (or tools/ffmpeg/bin), looked up from the working
        // directory and from the build output directory upwards.
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            {
                var local = Path.Combine(directory.FullName, "tools", "ffmpeg");
                yield return local;
                yield return Path.Combine(local, "bin");
            }
        }

        foreach (var directory in SplitPath(Environment.GetEnvironmentVariable("PATH")))
        {
            yield return directory;
        }

        if (!OperatingSystem.IsWindows())
        {
            yield break;
        }

        // The PATH stored in the registry is up to date even if this terminal was opened before installing.
        foreach (var target in new[] { EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine })
        {
            foreach (var directory in SplitPath(Environment.GetEnvironmentVariable("PATH", target)))
            {
                yield return directory;
            }
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        yield return Path.Combine(localAppData, "Microsoft", "WinGet", "Links");

        var wingetPackages = Path.Combine(localAppData, "Microsoft", "WinGet", "Packages");
        if (Directory.Exists(wingetPackages))
        {
            foreach (var package in Directory.EnumerateDirectories(wingetPackages, "Gyan.FFmpeg*"))
            {
                foreach (var bin in Directory.EnumerateDirectories(package, "bin", SearchOption.AllDirectories))
                {
                    yield return bin;
                }
            }
        }
    }

    private static IEnumerable<string> SplitPath(string? path) =>
        (path ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(directory => Environment.ExpandEnvironmentVariables(directory.Trim('"')));

    private static (int Numerator, int Denominator) ParseRational(string? text)
    {
        var parts = (text ?? "0/1").Split('/');
        var numerator = int.Parse(parts[0], Invariant);
        var denominator = parts.Length > 1 ? int.Parse(parts[1], Invariant) : 1;
        return denominator == 0 ? (0, 1) : (numerator, denominator);
    }

    private static async Task<string> RunProcessAsync(
        string executable, IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(ResolveTool(executable))
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Could not start {executable}");

        // Cancelling (e.g. the Cancel button in the GUI) stops the running ffmpeg instead of letting it finish.
        using var killOnCancel = cancellationToken.Register(() =>
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }
        });

        // Read both streams concurrently so a full pipe buffer can never deadlock the child process.
        var standardOutputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var standardErrorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        var standardOutput = await standardOutputTask;
        var standardError = await standardErrorTask;
        cancellationToken.ThrowIfCancellationRequested();

        if (process.ExitCode != 0)
        {
            var commandLine = new StringBuilder(executable);
            foreach (var argument in startInfo.ArgumentList)
            {
                commandLine.Append(' ').Append(argument.Contains(' ') ? $"\"{argument}\"" : argument);
            }

            throw new InvalidOperationException(
                $"{executable} failed with exit code {process.ExitCode}.\nCommand: {commandLine}\n{standardError}");
        }

        return standardOutput;
    }
}
