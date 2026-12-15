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
    /// <param name="progress">Optional: receives the steps of the render and how far each one is, for a progress bar.</param>
    /// <returns>The full path of the written video.</returns>
    public static async Task<string> RenderAsync(
        RenderSettings settings, string projectDirectory, CancellationToken cancellationToken = default,
        RenderProgress? progress = null)
    {
        progress ??= new RenderProgress();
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
        // Drum hits (channel 10) have no pitch: they are played with the drum kit and get no picture of their own.
        var segmentsByTrack = new List<(int TrackIndex, List<Segment> Segments, List<NoteEvent> Notes)>();
        var drumHits = new List<NoteEvent>();
        foreach (var trackIndex in trackIndices)
        {
            var extractedNotes = song.Extractor.ExtractNotes(trackIndex, settings.IncludeDrums);
            var trackDrumHits = extractedNotes.Where(DrumMixer.IsDrum).ToList();
            extractedNotes = extractedNotes.Where(note => !DrumMixer.IsDrum(note)).ToList();

            // Remove unwanted notes (matched on the original pitch, before transposing).
            var exclusions = settings.ExcludedNotes.Where(exclusion => exclusion.TrackIndex == trackIndex).ToList();
            if (exclusions.Count > 0)
            {
                var countBefore = extractedNotes.Count + trackDrumHits.Count;
                extractedNotes = extractedNotes
                    .Where(note => !exclusions.Any(exclusion => exclusion.Matches(note.Pitch)))
                    .ToList();
                trackDrumHits = trackDrumHits
                    .Where(note => !exclusions.Any(exclusion => exclusion.Matches(note.Pitch)))
                    .ToList();
                Console.WriteLine($"Track {trackIndex}: removed {countBefore - extractedNotes.Count - trackDrumHits.Count} note(s) "
                    + $"({string.Join(", ", exclusions.Select(exclusion => exclusion.Text))}).");
            }

            if (trackDrumHits.Count > 0)
            {
                Console.WriteLine($"Track {trackIndex}: {trackDrumHits.Count} drum hit(s), played with the drum kit.");
                drumHits.AddRange(trackDrumHits.Select(note =>
                    note with { StartSeconds = note.StartSeconds * stretch, EndSeconds = note.EndSeconds * stretch }));
                if (extractedNotes.Count == 0)
                {
                    // A pure drum track: heard, but not shown.
                    continue;
                }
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

        // Hidden tracks are heard but not shown, like drums.
        bool IsHidden(int trackIndex) => settings.HiddenTracks.Contains(trackIndex);
        foreach (var track in segmentsByTrack.Where(track => IsHidden(track.TrackIndex)))
        {
            Console.WriteLine($"Track {track.TrackIndex}: sound only, no picture.");
        }

        if (segmentsByTrack.All(track => IsHidden(track.TrackIndex)))
        {
            throw new InvalidOperationException(
                "No selected track has a picture (drum tracks and hidden tracks are only heard): "
                + "select or show at least one other track.");
        }

        // Every shown track gets a pause at the end, so all track videos last until the end of the song: as long as
        // the longest shown track, and as long as drums or hidden tracks that go on after the last shown note.
        // ffmpeg's split screen (xstack) cannot handle a tile whose video ends early: the picture stopped there,
        // and with padding inside ffmpeg (tpad) it hung.
        var songEnd = Math.Max(
            drumHits.Count > 0 ? drumHits.Max(hit => hit.EndSeconds) : 0,
            segmentsByTrack
                .Where(track => track.Segments.Count > 0)
                .Select(track => track.Segments[^1].EndSeconds)
                .DefaultIfEmpty(0)
                .Max());
        foreach (var track in segmentsByTrack.Where(track => !IsHidden(track.TrackIndex)))
        {
            var trackEnd = track.Segments.Count > 0 ? track.Segments[^1].EndSeconds : 0;
            if (songEnd > trackEnd)
            {
                track.Segments.Add(new Segment(null, trackEnd, songEnd));
            }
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
            drumHits = ClipNotesToWindow(drumHits, previewStart, previewEnd);
        }

        var shownTracks = segmentsByTrack.Where(track => !IsHidden(track.TrackIndex)).ToList();
        var hiddenTracks = segmentsByTrack.Where(track => IsHidden(track.TrackIndex)).ToList();

        cancellationToken.ThrowIfCancellationRequested();
        await FFmpeg.EnsureInstalledAsync();

        // Every track plays from its own recording; tracks with the same recording share it and its clips.
        // The first shown track's recording leads: its size and frame rate are those of the split screen.
        var recordingOf = segmentsByTrack.ToDictionary(
            track => track.TrackIndex, track => settings.RecordingFor(track.TrackIndex));
        var leadRecording = recordingOf[shownTracks[0].TrackIndex];
        var recordings = new Dictionary<RecordingSource, LoadedRecording>();
        foreach (var recording in recordingOf.Values.Prepend(leadRecording).Distinct())
        {
            var videoPath = ProjectPaths.ResolveInputPath(recording.VideoPath, projectDirectory);
            var timestampsPath = ProjectPaths.ResolveInputPath(recording.TimestampsPath, projectDirectory);
            var info = await FFmpeg.ProbeAsync(videoPath, cancellationToken);
            Console.WriteLine($"Recording {recording.VideoPath}: {info.Width}x{info.Height} @ {info.Fps:0.###} fps, "
                + $"{info.DurationSeconds:0.##}s, audio: {(info.HasAudio ? "yes" : "no")}");

            var library = new NoteSampleLibrary(
                NoteSampleLibrary.ReadTimestampsFile(timestampsPath), info.DurationSeconds, recording.BasePitch,
                settings.SampleOffsetSeconds);
            Console.WriteLine($"  recorded notes: {library.Samples.Count} "
                + $"({NoteNames.ToName(library.LowestPitch)}..{NoteNames.ToName(library.HighestPitch)})");
            recordings[recording] = new LoadedRecording(videoPath, info, library);
        }

        if (settings.SampleOffsetSeconds != 0)
        {
            Console.WriteLine($"Recording start times shifted by {settings.SampleOffsetSeconds:+0.###;-0.###}s.");
        }

        var videoInfo = recordings[leadRecording].Info;
        bool HasAudio(int trackIndex) => recordings[recordingOf[trackIndex]].Info.HasAudio;

        var outputPath = settings.OutputPath is not null
            ? Path.GetFullPath(settings.OutputPath, projectDirectory)
            : Path.Combine(projectDirectory, "output", settings.PreviewStartSeconds is null
                ? DefaultOutputName(midiPath, trackIndices)
                : Path.ChangeExtension(DefaultOutputName(midiPath, trackIndices), null) + "_preview.mp4");

        var cacheRoot = Path.Combine(projectDirectory, ".cache");

        // BadApplify works on the finished video: render to a temporary file first, then apply the silhouette.
        // The silhouette video is checked now, so a wrong path fails before the long render.
        string? badAppleVideoPath = null;
        var renderedPath = outputPath;
        if (settings.BadApplify)
        {
            badAppleVideoPath = ResolveBadAppleVideo(settings.BadAppleVideoPath, projectDirectory);
            renderedPath = Path.Combine(cacheRoot, $"badapple_{Guid.NewGuid():N}.mp4");
            Console.WriteLine($"BadApplify: colors are inverted where {settings.BadAppleVideoPath} is black.");
        }

        // A preview renders its clips small from the start, so the whole (split-screen) picture fits the preview size.
        (int Width, int Height)? tileSize = null;
        var maxCombinedHeight = settings.MaxSplitScreenHeight;
        if (settings.PreviewStartSeconds is not null && settings.PreviewHeight > 0)
        {
            tileSize = VideoCombiner.FitTile(
                Math.Max(1, shownTracks.Count), videoInfo.Width, videoInfo.Height, settings.PreviewHeight);
            maxCombinedHeight = maxCombinedHeight > 0
                ? Math.Min(maxCombinedHeight, settings.PreviewHeight)
                : settings.PreviewHeight;
            Console.WriteLine($"Preview resolution: up to {settings.PreviewHeight}p "
                + $"(tiles of {tileSize.Value.Width}x{tileSize.Value.Height}).");
        }

        // Every tile has the lead's size: the other recordings are rendered at it too (fitted with black bars when
        // their shape differs), so the split screen can place them side by side.
        var leadSize = tileSize ?? (videoInfo.Width, videoInfo.Height);
        var renderers = recordings.ToDictionary(
            entry => entry.Key,
            entry => new VideoRenderer(
                entry.Value.VideoPath, entry.Value.Info, entry.Value.Library, cacheRoot, settings.HoldLastFrame,
                entry.Key == leadRecording ? tileSize : leadSize));
        var leadRenderer = renderers[leadRecording];
        VideoRenderer RendererOf(int trackIndex) => renderers[recordingOf[trackIndex]];
        if (settings.HoldLastFrame)
        {
            Console.WriteLine("Pauses between notes keep the last picture instead of turning black.");
        }

        var useChords = settings.ChordMode;
        var envelopes = segmentsByTrack.ToDictionary(
            track => track.TrackIndex, track => settings.EnvelopeFor(track.TrackIndex).Validated());
        foreach (var index in envelopes.Keys.Where(index => !HasAudio(index)).ToList())
        {
            if (useChords || !envelopes[index].IsNeutral)
            {
                Console.WriteLine($"Track {index}: its recording has no audio, so chord mode and the envelope are ignored.");
            }

            envelopes[index] = AdsrEnvelope.None;
        }

        foreach (var (index, envelope) in envelopes.Where(entry => !entry.Value.IsNeutral))
        {
            Console.WriteLine($"Track {index} envelope: {envelope}.");
        }

        bool LoopsHeldNotes(int trackIndex) => settings.LoopedTracks.Contains(trackIndex) && HasAudio(trackIndex);

        // Chord mode, envelopes and looped notes need the sound mixed separately from the picture: notes overlap there
        // (chords, release tails) or outlast their recording (loops), which the clip-by-clip audio of the picture
        // cannot do. One mixer per recording, shared by its tracks.
        var audioMixers = recordings.ToDictionary(
            entry => entry.Key,
            entry => new NoteAudioMixer(
                entry.Value.VideoPath, entry.Value.Info, entry.Value.Library, renderers[entry.Key].CacheDirectory));
        NoteAudioMixer MixerOf(int trackIndex) => audioMixers[recordingOf[trackIndex]];

        // Chord mode plays every note; otherwise the sound follows the notes shown in the picture.
        List<NoteEvent> HeardNotes(int trackIndex, List<Segment> segments, List<NoteEvent> notes) => useChords
            ? notes
            : segments
                .Where(segment => segment.Pitch is not null)
                .Select(segment => new NoteEvent(segment.Pitch!.Value, segment.StartSeconds, segment.EndSeconds, trackIndex, 0))
                .ToList();

        foreach (var track in hiddenTracks.Where(track => !HasAudio(track.TrackIndex)))
        {
            Console.WriteLine($"Note: track {track.TrackIndex} is sound only, but its recording has no audio: it is silent.");
        }

        hiddenTracks.RemoveAll(track => !HasAudio(track.TrackIndex));

        // Drums and hidden tracks are sound-only layers: the shown tracks are first rendered to a temporary file
        // and the layers are mixed under it afterwards.
        var hasSoundLayers = drumHits.Count > 0 || hiddenTracks.Count > 0;
        var withoutLayersPath = hasSoundLayers
            ? Path.Combine(cacheRoot, $"nolayers_{Guid.NewGuid():N}.mp4")
            : renderedPath;

        // The clips of all shown tracks are rendered in one batch first: a clip shared by several tracks is rendered
        // once, and all workers stay busy until the last clip.
        bool NeedsOwnMix(int trackIndex) =>
            HasAudio(trackIndex) && (useChords || !envelopes[trackIndex].IsNeutral || LoopsHeldNotes(trackIndex));
        var clipBatches = shownTracks
            .GroupBy(track => recordingOf[track.TrackIndex])
            .Select(group => (Renderer: renderers[group.Key],
                Batch: renderers[group.Key].PlanClips(group.Select(track => (IReadOnlyList<Segment>)track.Segments))))
            .ToList();
        var missingClipCount = clipBatches.Sum(entry => entry.Batch.MissingCount);

        // The steps of the progress bar. The weights are rough guesses of the seconds each step takes on a
        // 6-core PC (measured with 53 tracks), relative to the video length; only their ratio matters.
        var videoSeconds = shownTracks.Max(track => track.Segments.Count > 0 ? track.Segments[^1].EndSeconds : 0);
        var clipStep = progress.AddStep("Rendering clips", 0.1 * missingClipCount);
        var pictureSteps = new Dictionary<int, RenderProgress.Step>();
        var soundSteps = new Dictionary<int, RenderProgress.Step>();
        foreach (var (trackIndex, _, _) in shownTracks)
        {
            pictureSteps[trackIndex] = progress.AddStep($"Track {trackIndex}: joining the clips", 0.3 + 0.004 * videoSeconds);
            if (NeedsOwnMix(trackIndex))
            {
                soundSteps[trackIndex] = progress.AddStep($"Track {trackIndex}: mixing the sound", 0.1 + 0.003 * videoSeconds);
            }
        }

        // Combining decodes every track video at once, so it grows with the number of tracks.
        var combineStep = shownTracks.Count > 1
            ? progress.AddStep($"Combining {shownTracks.Count} tracks into a split-screen video",
                0.005 * shownTracks.Count * videoSeconds)
            : null;
        var layerSteps = hiddenTracks.ToDictionary(
            track => track.TrackIndex,
            track => progress.AddStep($"Track {track.TrackIndex}: mixing the sound (sound only)", 0.01 * videoSeconds));
        var drumStep = drumHits.Count > 0 ? progress.AddStep("Mixing the drums", 0.01 * videoSeconds) : null;
        var overlayStep = hasSoundLayers
            ? progress.AddStep("Mixing the sound-only layers into the video", 0.01 * videoSeconds)
            : null;
        var badAppleStep = badAppleVideoPath is not null
            ? progress.AddStep("BadApplifying", (shownTracks.Count > 1 ? 0.25 : 0.05) * videoSeconds)
            : null;

        // One track renders straight to the output; several tracks render to temporary files that are then tiled and mixed.
        var trackVideoPaths = new List<string>();
        var layerPaths = new List<string>();
        var stepStopwatch = Stopwatch.StartNew();
        try
        {
            // The recordings' clips one recording after the other; each one already keeps all workers busy.
            clipStep.Begin();
            var clipsDone = 0;
            foreach (var (clipRenderer, batch) in clipBatches)
            {
                var before = clipsDone;
                await clipRenderer.RenderClipsAsync(batch, cancellationToken, fraction =>
                    clipStep.Report((before + fraction * batch.MissingCount) / Math.Max(1, missingClipCount)));
                clipsDone += batch.MissingCount;
            }

            clipStep.Complete();

            // Every path is known (and cleaned up in finally) before the first track starts.
            var trackOutputPaths = shownTracks.ToDictionary(
                track => track.TrackIndex,
                track => shownTracks.Count == 1
                    ? withoutLayersPath
                    : Path.Combine(cacheRoot, $"track{track.TrackIndex}_{Guid.NewGuid():N}.mp4"));
            if (shownTracks.Count > 1)
            {
                trackVideoPaths.AddRange(shownTracks.Select(track => trackOutputPaths[track.TrackIndex]));
            }

            // The tracks are processed side by side: joining the clips, mixing and muxing the sound each use about
            // one core. Each track collects its log lines and prints them as one block when it is done.
            var finishedTracks = 0;
            var consoleGate = new object();
            if (shownTracks.Count > 1)
            {
                progress.SetStage($"Rendering {shownTracks.Count} tracks");
            }

            var trackOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = shownTracks.Count == 1 ? 1 : TrackParallelism,
                CancellationToken = cancellationToken,
            };
            await Parallel.ForEachAsync(shownTracks, trackOptions, async (track, trackToken) =>
            {
                var (trackIndex, segments, notes) = track;
                var lines = new List<string>();
                void Log(string line)
                {
                    if (shownTracks.Count == 1)
                    {
                        Console.WriteLine(line); // a single track keeps its live log
                    }
                    else
                    {
                        lines.Add(line);
                    }
                }

                var trackOutputPath = trackOutputPaths[trackIndex];
                var pictureStep = pictureSteps[trackIndex];
                if (shownTracks.Count == 1)
                {
                    pictureStep.Begin();
                }

                var renderer = RendererOf(trackIndex);
                VideoRenderer.RenderStats stats;
                if (!NeedsOwnMix(trackIndex))
                {
                    stats = await renderer.RenderAsync(segments, trackOutputPath, trackToken, pictureStep.Report, Log);
                    pictureStep.Complete();
                }
                else
                {
                    // Render the picture as usual, then replace its sound with the mix of all notes.
                    var pictureOnlyPath = Path.Combine(cacheRoot, $"picture{trackIndex}_{Guid.NewGuid():N}.mp4");
                    var mixPath = Path.ChangeExtension(pictureOnlyPath, ".f32");
                    try
                    {
                        stats = await renderer.RenderAsync(segments, pictureOnlyPath, trackToken, pictureStep.Report, Log);
                        pictureStep.Complete();
                        var soundStep = soundSteps[trackIndex];
                        if (shownTracks.Count == 1)
                        {
                            soundStep.Begin();
                        }

                        await MixerOf(trackIndex).MixAsync(
                            HeardNotes(trackIndex, segments, notes), segments[^1].EndSeconds,
                            useChords && settings.BalanceChordVolume, envelopes[trackIndex], mixPath, trackToken, Log,
                            LoopsHeldNotes(trackIndex));
                        soundStep.Report(0.7);
                        await NoteAudioMixer.MuxAsync(pictureOnlyPath, mixPath, trackOutputPath, trackToken);
                        soundStep.Complete();
                    }
                    finally
                    {
                        FFmpeg.TryDelete(pictureOnlyPath);
                        FFmpeg.TryDelete(mixPath);
                    }
                }

                if (stats.TransposedSegmentCount > 0)
                {
                    Log($"Note: {stats.TransposedSegmentCount} note(s) were outside the recorded range and moved by octaves.");
                }

                if (stats.UnplayableSegmentCount > 0)
                {
                    Log($"Warning: {stats.UnplayableSegmentCount} note(s) had no recording and became rests.");
                }

                if (shownTracks.Count > 1)
                {
                    var finished = Interlocked.Increment(ref finishedTracks);
                    lock (consoleGate)
                    {
                        Console.WriteLine($"--- Track {trackIndex} ({finished}/{shownTracks.Count} done) ---");
                        foreach (var line in lines)
                        {
                            Console.WriteLine(line);
                        }
                    }

                    progress.SetStage($"Rendering {shownTracks.Count} tracks ({finished} done)");
                }
            });

            if (trackVideoPaths.Count > 1)
            {
                Console.WriteLine($"All tracks rendered in {stepStopwatch.Elapsed.TotalSeconds:0.#}s.");
                stepStopwatch.Restart();
                Console.WriteLine($"Combining {trackVideoPaths.Count} tracks into a split-screen video...");
                var volumes = shownTracks
                    .Select(track => settings.TrackVolumes.GetValueOrDefault(track.TrackIndex, 1.0))
                    .ToList();
                combineStep!.Begin();
                var combinedLength = shownTracks.Max(track => track.Segments.Count > 0 ? track.Segments[^1].EndSeconds : 0);
                // Recordings with another frame rate are brought to the lead's, so the tiles stay in step.
                var mixedFrameRates = shownTracks.Any(track =>
                    recordings[recordingOf[track.TrackIndex]].Info.FpsRational != videoInfo.FpsRational);
                await VideoCombiner.CombineAsync(
                    trackVideoPaths, volumes, leadRenderer.OutputWidth, leadRenderer.OutputHeight, withoutLayersPath,
                    cancellationToken, combinedLength, combineStep.Report, maxCombinedHeight,
                    mixedFrameRates ? videoInfo.FpsRational : null);
                combineStep.Complete();
                Console.WriteLine($"Combined in {stepStopwatch.Elapsed.TotalSeconds:0.#}s.");
            }

            if (hasSoundLayers)
            {
                var videoLength = (await FFmpeg.ProbeAsync(withoutLayersPath, cancellationToken)).DurationSeconds;
                var layers = new List<(string RawPath, double Volume)>();

                foreach (var (trackIndex, segments, notes) in hiddenTracks)
                {
                    Console.WriteLine($"--- Track {trackIndex} (sound only) ---");
                    layerSteps[trackIndex].Begin();
                    var layerPath = Path.Combine(cacheRoot, $"layer{trackIndex}_{Guid.NewGuid():N}.f32");
                    layerPaths.Add(layerPath);
                    await MixerOf(trackIndex).MixAsync(
                        HeardNotes(trackIndex, segments, notes), videoLength, useChords && settings.BalanceChordVolume,
                        envelopes[trackIndex], layerPath, cancellationToken, loopHeldNotes: LoopsHeldNotes(trackIndex));
                    layers.Add((layerPath, settings.TrackVolumes.GetValueOrDefault(trackIndex, 1.0)));
                    layerSteps[trackIndex].Complete();
                }

                if (drumHits.Count > 0)
                {
                    Console.WriteLine("--- Drums ---");
                    drumStep!.Begin();
                    var drumsPath = Path.Combine(cacheRoot, $"drums_{Guid.NewGuid():N}.f32");
                    layerPaths.Add(drumsPath);
                    // The drum mixer applies the track volumes itself, per hit.
                    await new DrumMixer(projectDirectory, cacheRoot, videoInfo).MixAsync(
                        drumHits, settings.TrackVolumes, videoLength, drumsPath, cancellationToken);
                    layers.Add((drumsPath, 1.0));
                    drumStep.Complete();
                }

                // With several shown tracks their volumes are already applied by the split-screen mix.
                var shownVolume = shownTracks.Count == 1
                    ? settings.TrackVolumes.GetValueOrDefault(shownTracks[0].TrackIndex, 1.0)
                    : 1.0;
                Console.WriteLine("Mixing the sound-only layers into the video...");
                overlayStep!.Begin();
                await AudioOverlay.AddAsync(
                    withoutLayersPath, shownVolume, layers, renderedPath, cancellationToken, overlayStep.Report);
                overlayStep.Complete();
            }

            if (badAppleVideoPath is not null)
            {
                Console.WriteLine("BadApplifying...");
                // The silhouette runs along the song, so a preview starts it at the preview's position in the song.
                var songTime = Math.Max(0, settings.PreviewStartSeconds ?? 0);
                badAppleStep!.Begin();
                await BadApplifier.ApplyAsync(
                    renderedPath, badAppleVideoPath, outputPath, songTime, cancellationToken, badAppleStep.Report);
                badAppleStep.Complete();
            }
        }
        finally
        {
            foreach (var path in trackVideoPaths.Concat(layerPaths))
            {
                FFmpeg.TryDelete(path);
            }

            if (withoutLayersPath != renderedPath)
            {
                FFmpeg.TryDelete(withoutLayersPath);
            }

            if (renderedPath != outputPath)
            {
                FFmpeg.TryDelete(renderedPath);
            }
        }

        progress.Finish();
        Console.WriteLine($"Done in {stopwatch.Elapsed.TotalSeconds:0.#}s: {outputPath}");
        return outputPath;
    }

    /// <summary>
    /// How many tracks are processed at the same time. Most of the work per track uses about one core; leave some
    /// room for ffmpeg's own threads. Each track with mixed sound also holds its whole sound in memory
    /// (about 23 MB per minute), which limits this too.
    /// </summary>
    private static int TrackParallelism => Math.Clamp(Environment.ProcessorCount * 2 / 3, 2, 6);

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

    /// <summary>A recording read for a render: the video's full path and facts, and where each note is in it.</summary>
    private sealed record LoadedRecording(string VideoPath, MediaInfo Info, NoteSampleLibrary Library);

    private static string ResolveBadAppleVideo(string path, string projectDirectory)
    {
        try
        {
            return ProjectPaths.ResolveInputPath(path, projectDirectory);
        }
        catch (FileNotFoundException)
        {
            throw new FileNotFoundException(
                $"BadApplify needs a black-and-white silhouette video, but '{path}' was not found. "
                + "It is not included: put one there (e.g. the \"Bad Apple!!\" shadow-art video) or choose another file.");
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
