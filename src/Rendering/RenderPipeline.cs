using System.Diagnostics;
using Midi2Vidi.Midi;
using Midi2Vidi.Video;

namespace Midi2Vidi.Rendering;

/// <summary>A parsed MIDI file with its tempo map and track overview.</summary>
public sealed class MidiSong
{
    private MidiSong(string filePath, MidiParser midi, TempoMap tempoMap, NoteExtractor extractor, IReadOnlyList<TrackSummary> tracks)
    {
        FilePath = filePath;
        Midi = midi;
        TempoMap = tempoMap;
        Extractor = extractor;
        Tracks = tracks;
    }

    public string FilePath { get; }
    public MidiParser Midi { get; }
    public TempoMap TempoMap { get; }
    public NoteExtractor Extractor { get; }
    public IReadOnlyList<TrackSummary> Tracks { get; }

    public static MidiSong Load(string filePath, bool includeDrums)
    {
        var midi = new MidiParser(filePath);
        var tempoMap = new TempoMap(midi);
        var extractor = new NoteExtractor(midi, tempoMap);
        return new MidiSong(filePath, midi, tempoMap, extractor, extractor.SummarizeTracks(includeDrums));
    }

    public void PrintSummary()
    {
        Console.WriteLine($"MIDI file: {FilePath}");
        Console.WriteLine($"Format {Midi.Format}, {Midi.TracksCount} track(s), {Midi.TicksPerQuarterNote} ticks/quarter, "
            + $"start tempo {TempoMap.InitialBpm:0.##} BPM, {TempoMap.TempoChangeCount} tempo change(s)");
        foreach (var summary in Tracks)
        {
            Console.WriteLine("  " + summary);
        }
    }
}

/// <summary>Turns a MIDI file plus <see cref="RenderSettings"/> into a video. Progress is written to the console.</summary>
public static class RenderPipeline
{
    /// <returns>The full path of the written video.</returns>
    public static async Task<string> RenderAsync(
        RenderSettings settings, string projectDirectory, CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        var midiPath = ProjectPaths.ResolveInputPath(settings.MidiPath, projectDirectory);
        var song = MidiSong.Load(midiPath, settings.IncludeDrums);
        song.PrintSummary();
        var trackSummaries = song.Tracks;

        var trackIndices = settings.TrackIndices.Count > 0
            ? settings.TrackIndices
            : new List<int>
            {
                trackSummaries.FirstOrDefault(summary => summary.NoteCount > 0)?.TrackIndex
                    ?? throw new InvalidOperationException("The MIDI file contains no notes."),
            };
        foreach (var index in trackIndices)
        {
            if (index < 0 || index >= trackSummaries.Count)
            {
                throw new ArgumentException($"Track {index} does not exist (valid: 0..{trackSummaries.Count - 1}).");
            }
        }

        if (settings.Transpose != 0)
        {
            Console.WriteLine($"Transposed by {settings.Transpose:+0;-0} semitone(s).");
        }

        // Changing the start tempo by N BPM stretches the whole song proportionally (later tempo changes included).
        var stretch = 1.0;
        if (settings.BpmOffset != 0)
        {
            var newInitialBpm = song.TempoMap.InitialBpm + settings.BpmOffset;
            if (newInitialBpm <= 0)
            {
                throw new ArgumentException($"A tempo change of {settings.BpmOffset} BPM would make the tempo {newInitialBpm:0.##} BPM.");
            }

            stretch = song.TempoMap.InitialBpm / newInitialBpm;
            Console.WriteLine($"Tempo changed by {settings.BpmOffset:+0.##;-0.##} BPM: start tempo {newInitialBpm:0.##} BPM "
                + $"(all note lengths x{stretch:0.###}).");
        }

        // Segments = the highest-note line shown in the picture; Notes = every note (heard in chord mode).
        var segmentsByTrack = new List<(int TrackIndex, List<Segment> Segments, List<NoteEvent> Notes)>();
        foreach (var trackIndex in trackIndices)
        {
            var extractedNotes = song.Extractor.ExtractNotes(trackIndex, settings.IncludeDrums);

            // Remove unwanted notes (matched on the original pitch, before transposing).
            var exclusions = settings.ExcludedNotes.Where(exclusion => exclusion.TrackIndex == trackIndex).ToList();
            if (exclusions.Count > 0)
            {
                var countBefore = extractedNotes.Count;
                extractedNotes = extractedNotes
                    .Where(note => !exclusions.Any(exclusion => exclusion.Matches(note.Pitch)))
                    .ToList();
                Console.WriteLine($"Track {trackIndex}: removed {countBefore - extractedNotes.Count} note(s) "
                    + $"({string.Join(", ", exclusions.Select(exclusion => exclusion.Text))}).");
            }

            var trackTranspose = settings.Transpose + settings.TrackTransposes.GetValueOrDefault(trackIndex, 0);
            if (settings.TrackTransposes.ContainsKey(trackIndex))
            {
                Console.WriteLine($"Track {trackIndex}: transposed by {trackTranspose:+0;-0} semitone(s) in total.");
            }

            var notes = extractedNotes
                .Select(note => note with { Pitch = Math.Clamp(note.Pitch + trackTranspose, 0, 127) })
                .ToList();
            var segments = MonophonicReducer.Reduce(notes)
                .Select(segment => segment with
                {
                    StartSeconds = segment.StartSeconds * stretch,
                    EndSeconds = segment.EndSeconds * stretch,
                })
                .ToList();

            var songLengthSeconds = segments.Count > 0 ? segments[^1].EndSeconds : 0;
            Console.WriteLine($"Track {trackIndex}: {notes.Count} notes -> {segments.Count} segments, "
                + $"length {FormatTime(songLengthSeconds)}");
            if (notes.Count == 0)
            {
                throw new InvalidOperationException($"Track {trackIndex} has no notes.");
            }

            var stretchedNotes = notes
                .Select(note => note with { StartSeconds = note.StartSeconds * stretch, EndSeconds = note.EndSeconds * stretch })
                .ToList();
            segmentsByTrack.Add((trackIndex, segments, stretchedNotes));
        }

        if (settings.PreviewStartSeconds is double requestedStart)
        {
            var songLength = segmentsByTrack.Max(track => track.Segments.Count > 0 ? track.Segments[^1].EndSeconds : 0);
            var previewStart = Math.Max(0, requestedStart);
            if (previewStart >= songLength)
            {
                throw new ArgumentException(
                    $"The preview starts at {FormatTime(previewStart)}, after the end of the song ({FormatTime(songLength)}).");
            }

            var previewEnd = Math.Min(songLength, previewStart + settings.PreviewLengthSeconds);
            Console.WriteLine($"Preview: {FormatTime(previewStart)} - {FormatTime(previewEnd)}");
            segmentsByTrack = segmentsByTrack
                .Select(track => (
                    track.TrackIndex,
                    ClipToWindow(track.Segments, previewStart, previewEnd),
                    ClipNotesToWindow(track.Notes, previewStart, previewEnd)))
                .ToList();
        }

        cancellationToken.ThrowIfCancellationRequested();
        await FFmpeg.EnsureInstalledAsync();

        var videoPath = ProjectPaths.ResolveInputPath(settings.VideoPath, projectDirectory);
        var timestampsPath = ProjectPaths.ResolveInputPath(settings.TimestampsPath, projectDirectory);
        var videoInfo = await FFmpeg.ProbeAsync(videoPath, cancellationToken);
        Console.WriteLine($"Source video: {videoInfo.Width}x{videoInfo.Height} @ {videoInfo.Fps:0.###} fps, "
            + $"{videoInfo.DurationSeconds:0.##}s, audio: {(videoInfo.HasAudio ? "yes" : "no")}");

        var sampleLibrary = new NoteSampleLibrary(
            NoteSampleLibrary.ReadTimestampsFile(timestampsPath), videoInfo.DurationSeconds, settings.BasePitch,
            settings.SampleOffsetSeconds);
        if (settings.SampleOffsetSeconds != 0)
        {
            Console.WriteLine($"Recording start times shifted by {settings.SampleOffsetSeconds:+0.###;-0.###}s.");
        }

        Console.WriteLine($"Recorded notes: {sampleLibrary.Samples.Count} "
            + $"({NoteNames.ToName(sampleLibrary.LowestPitch)}..{NoteNames.ToName(sampleLibrary.HighestPitch)})");

        var outputPath = settings.OutputPath is not null
            ? Path.GetFullPath(settings.OutputPath, projectDirectory)
            : Path.Combine(projectDirectory, "output", settings.PreviewStartSeconds is null
                ? DefaultOutputName(midiPath, trackIndices)
                : Path.ChangeExtension(DefaultOutputName(midiPath, trackIndices), null) + "_preview.mp4");

        var cacheRoot = Path.Combine(projectDirectory, ".cache");
        var renderer = new VideoRenderer(videoPath, videoInfo, sampleLibrary, cacheRoot, settings.HoldLastFrame);
        if (settings.HoldLastFrame)
        {
            Console.WriteLine("Pauses between notes keep the last picture instead of turning black.");
        }

        var useChords = settings.ChordMode;
        var envelopes = trackIndices.Distinct().ToDictionary(index => index, index => settings.EnvelopeFor(index).Validated());
        if (!videoInfo.HasAudio && (useChords || envelopes.Values.Any(envelope => !envelope.IsNeutral)))
        {
            Console.WriteLine("Note: the recording has no audio, so chord mode and the envelopes are ignored.");
            useChords = false;
            foreach (var index in envelopes.Keys.ToList())
            {
                envelopes[index] = AdsrEnvelope.None;
            }
        }

        foreach (var (index, envelope) in envelopes.Where(entry => !entry.Value.IsNeutral))
        {
            Console.WriteLine($"Track {index} envelope: {envelope}.");
        }

        // Chord mode and envelopes need the sound mixed separately from the picture: notes overlap there
        // (chords, release tails), which the clip-by-clip audio of the picture cannot do.
        var audioMixer = useChords || envelopes.Values.Any(envelope => !envelope.IsNeutral)
            ? new NoteAudioMixer(videoPath, videoInfo, sampleLibrary, renderer.CacheDirectory)
            : null;

        // One track renders straight to the output; several tracks render to temporary files that are then tiled and mixed.
        var trackVideoPaths = new List<string>();
        try
        {
            foreach (var (trackIndex, segments, notes) in segmentsByTrack)
            {
                var trackOutputPath = segmentsByTrack.Count == 1
                    ? outputPath
                    : Path.Combine(cacheRoot, $"track{trackIndex}_{Guid.NewGuid():N}.mp4");
                if (segmentsByTrack.Count > 1)
                {
                    trackVideoPaths.Add(trackOutputPath);
                    Console.WriteLine($"--- Track {trackIndex} ---");
                }

                var envelope = envelopes[trackIndex];
                if (audioMixer is null || (!useChords && envelope.IsNeutral))
                {
                    await renderer.RenderAsync(segments, trackOutputPath, cancellationToken);
                }
                else
                {
                    // Chord mode plays every note; otherwise the sound follows the notes shown in the picture.
                    var heardNotes = useChords
                        ? notes
                        : segments
                            .Where(segment => segment.Pitch is not null)
                            .Select(segment => new NoteEvent(segment.Pitch!.Value, segment.StartSeconds, segment.EndSeconds, trackIndex, 0))
                            .ToList();

                    // Render the picture as usual, then replace its sound with the mix of all notes.
                    var pictureOnlyPath = Path.Combine(cacheRoot, $"picture{trackIndex}_{Guid.NewGuid():N}.mp4");
                    var mixPath = Path.ChangeExtension(pictureOnlyPath, ".f32");
                    try
                    {
                        await renderer.RenderAsync(segments, pictureOnlyPath, cancellationToken);
                        await audioMixer.MixAsync(
                            heardNotes, segments[^1].EndSeconds, useChords && settings.BalanceChordVolume, envelope,
                            mixPath, cancellationToken);
                        await NoteAudioMixer.MuxAsync(pictureOnlyPath, mixPath, trackOutputPath, cancellationToken);
                    }
                    finally
                    {
                        FFmpeg.TryDelete(pictureOnlyPath);
                        FFmpeg.TryDelete(mixPath);
                    }
                }

                if (renderer.TransposedSegmentCount > 0)
                {
                    Console.WriteLine($"Note: {renderer.TransposedSegmentCount} note(s) were outside the recorded range and moved by octaves.");
                }

                if (renderer.UnplayableSegmentCount > 0)
                {
                    Console.WriteLine($"Warning: {renderer.UnplayableSegmentCount} note(s) had no recording and became rests.");
                }
            }

            if (trackVideoPaths.Count > 1)
            {
                Console.WriteLine($"Combining {trackVideoPaths.Count} tracks into a split-screen video...");
                var volumes = segmentsByTrack
                    .Select(track => settings.TrackVolumes.GetValueOrDefault(track.TrackIndex, 1.0))
                    .ToList();
                await VideoCombiner.CombineAsync(
                    trackVideoPaths, volumes, renderer.OutputWidth, renderer.OutputHeight, outputPath, cancellationToken);
            }
        }
        finally
        {
            foreach (var path in trackVideoPaths)
            {
                FFmpeg.TryDelete(path);
            }
        }

        Console.WriteLine($"Done in {stopwatch.Elapsed.TotalSeconds:0.#}s: {outputPath}");
        return outputPath;
    }

    public static string DefaultOutputName(string midiPath, IReadOnlyList<int> trackIndices) =>
        Path.GetFileNameWithoutExtension(midiPath)
        + (trackIndices.Count > 1 ? "_tracks" + string.Join("-", trackIndices) : "") + ".mp4";

    /// <summary>Lines that describe a failed render, for the console or the GUI log.</summary>
    public static IEnumerable<string> DescribeError(Exception exception)
    {
        yield return $"Error: {exception.Message}";
        if (exception is AggregateException aggregate)
        {
            foreach (var inner in aggregate.InnerExceptions.Take(3))
            {
                yield return inner.Message;
            }
        }
    }

    public static string FormatTime(double seconds) => TimeSpan.FromSeconds(seconds).ToString(@"mm\:ss\.fff");

    /// <summary>
    /// Keeps the notes that sound inside [start, end) and moves them so the window begins at 0. A note that began
    /// earlier keeps its negative start, so it is heard from the right point of its recording.
    /// </summary>
    private static List<NoteEvent> ClipNotesToWindow(IReadOnlyList<NoteEvent> notes, double start, double end) =>
        notes
            .Where(note => note.EndSeconds > start && note.StartSeconds < end)
            .Select(note => note with
            {
                StartSeconds = note.StartSeconds - start,
                EndSeconds = Math.Min(note.EndSeconds, end) - start,
            })
            .ToList();

    /// <summary>
    /// Cuts the timeline to [start, end) and moves it to begin at 0. The result always lasts exactly end - start,
    /// so all tracks of a split-screen preview have the same length.
    /// </summary>
    private static List<Segment> ClipToWindow(IReadOnlyList<Segment> segments, double start, double end)
    {
        var clipped = segments
            .Where(segment => segment.EndSeconds > start && segment.StartSeconds < end)
            .Select(segment => segment with
            {
                StartSeconds = Math.Max(segment.StartSeconds, start) - start,
                EndSeconds = Math.Min(segment.EndSeconds, end) - start,
            })
            .ToList();

        var covered = clipped.Count > 0 ? clipped[^1].EndSeconds : 0;
        if (covered < end - start)
        {
            clipped.Add(new Segment(null, covered, end - start));
        }

        return clipped;
    }
}

public static class ProjectPaths
{
    /// <summary>
    /// Walks up from the build output folder to the folder that contains the .csproj, so relative paths work
    /// no matter where `dotnet run` is started from.
    /// </summary>
    public static string FindProjectDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (directory.GetFiles("Midi2Vidi.csproj").Length > 0)
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return Environment.CurrentDirectory;
    }

    /// <summary>Relative input paths are tried against the current directory first, then the project directory.</summary>
    public static string ResolveInputPath(string path, string projectDirectory)
    {
        var fromCurrentDirectory = Path.GetFullPath(path);
        if (File.Exists(fromCurrentDirectory))
        {
            return fromCurrentDirectory;
        }

        var fromProjectDirectory = Path.GetFullPath(path, projectDirectory);
        if (File.Exists(fromProjectDirectory))
        {
            return fromProjectDirectory;
        }

        throw new FileNotFoundException($"File not found: {path}");
    }
}
