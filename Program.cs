using System.Globalization;
using Midi2Vidi.Gui;
using Midi2Vidi.Rendering;
using Midi2Vidi.Video;

// Usage:
//   dotnet run -- --gui [--port <number>]       start the GUI in the browser (same as `make startup`)
//   dotnet run -- [--midi <file.mid>] [--track <index>[,<index>...]] [--video <notes.mp4>] [--timestamps <notesTimestamps.txt>]
//                 [--base-pitch <midi number of first recorded note>] [--out <output.mp4>] [--include-drums] [--list-tracks]
//                 [--volume <track>=<factor>[,...], e.g. 2=0.6,3=0.6]
//                 [--hide <track>[,...]]        selected tracks that are heard but get no picture
//                 [--exclude-notes <track>=<note>[,...], e.g. 0=G3 or 0=G for every octave]
//                 [--transpose <semitones, e.g. 12>] [--track-transpose <track>=<semitones>[,...], added on top] [--bpm-offset <bpm, e.g. -20>] [--sample-offset <seconds, e.g. 0.04>]
//                 [--preview-start <seconds>]   render only 15 seconds starting there
//                 [--chords]                    hear every note of a chord (the picture shows the highest note)
//                 [--balance-chords]            with --chords: notes sounding together are made quieter
//                 [--hold-frame]                pauses keep the last picture instead of turning black (no flicker)
//                 [--max-height <pixels>]       split screen fits into 16:9 at this height (default 1080, 0 = no limit)
//                 [--preview-height <pixels>]   a preview fits into 16:9 at this height (default 240, 0 = full size)
//                 [--bad-apple [<silhouette.mp4>]]  easter egg: invert the colors where the silhouette video is black
//                                               (default assets/badapple.mp4; not included, supply your own)
//                 [--adsr <attack>,<decay>,<sustain>,<release>]  note envelope, e.g. 0.01,0.1,0.8,0.3
//                                               (seconds, sustain level 0..1, seconds; the release lets notes ring on)
//                 [--track-adsr <track>=<attack>,<decay>,<sustain>,<release>]  envelope for one track (repeatable)
//                 [--preview-length <seconds>]  length of the preview (default 10)
//   dotnet run -- --detect-timestamps [--video <recording.mp4>] [--sensitivity <0..1>] [--out <timestamps.txt>]
//                                               find the start of every note in a recording (prints them without --out)

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

try
{
    var options = CommandLineOptions.Parse(args);
    var projectDirectory = ProjectPaths.FindProjectDirectory();

    if (options.Gui)
    {
        await GuiServer.RunAsync(projectDirectory, options.Port);
        return 0;
    }

    if (options.DetectTimestamps)
    {
        var videoPath = ProjectPaths.ResolveInputPath(options.Settings.VideoPath, projectDirectory);
        await FFmpeg.EnsureInstalledAsync();
        var result = await NoteDetector.DetectAsync(videoPath, options.Sensitivity);
        foreach (var warning in result.Warnings)
        {
            Console.WriteLine("  " + warning);
        }

        var text = result.ToTimestampsText(options.Settings.VideoPath);
        if (options.Settings.OutputPath is string outputPath)
        {
            File.WriteAllText(Path.GetFullPath(outputPath), text);
            Console.WriteLine($"{result.FoundCount} note(s) written to {outputPath}"
                + (result.BasePitch is int basePitch ? $", first note {Midi2Vidi.Midi.NoteNames.ToName(basePitch)} (--base-pitch {basePitch})." : "."));
        }
        else
        {
            Console.Write(text);
        }

        return 0;
    }

    if (options.ListTracksOnly)
    {
        var midiPath = ProjectPaths.ResolveInputPath(options.Settings.MidiPath, projectDirectory);
        MidiSong.Load(midiPath, options.Settings.IncludeDrums).PrintSummary();
        return 0;
    }

    await RenderPipeline.RenderAsync(options.Settings, projectDirectory);
    return 0;
}
catch (Exception exception)
{
    foreach (var line in RenderPipeline.DescribeError(exception))
    {
        Console.Error.WriteLine(line);
    }

    return 1;
}

internal sealed class CommandLineOptions
{
    public RenderSettings Settings { get; } = new();
    public bool ListTracksOnly { get; private set; }
    public bool Gui { get; private set; }
    public bool DetectTimestamps { get; private set; }
    public double Sensitivity { get; private set; } = 0.5;
    public int Port { get; private set; } = GuiServer.DefaultPort;

    public static CommandLineOptions Parse(string[] arguments)
    {
        var options = new CommandLineOptions();
        var settings = options.Settings;
        for (var argumentIndex = 0; argumentIndex < arguments.Length; argumentIndex++)
        {
            var name = arguments[argumentIndex];
            string NextValue() => argumentIndex + 1 < arguments.Length
                ? arguments[++argumentIndex]
                : throw new ArgumentException($"Missing value after {name}");

            switch (name)
            {
                case "--gui": options.Gui = true; break;
                case "--detect-timestamps": options.DetectTimestamps = true; break;
                case "--sensitivity": options.Sensitivity = double.Parse(NextValue(), CultureInfo.InvariantCulture); break;
                case "--port": options.Port = int.Parse(NextValue(), CultureInfo.InvariantCulture); break;
                case "--midi": settings.MidiPath = NextValue(); break;
                case "--video": settings.VideoPath = NextValue(); break;
                case "--timestamps": settings.TimestampsPath = NextValue(); break;
                case "--out": settings.OutputPath = NextValue(); break;
                case "--track":
                    // Accepts "1", "1,3" and repeated --track options.
                    settings.TrackIndices.AddRange(NextValue()
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(value => int.Parse(value, CultureInfo.InvariantCulture)));
                    break;
                case "--base-pitch": settings.BasePitch = int.Parse(NextValue(), CultureInfo.InvariantCulture); break;
                case "--track-transpose":
                    // "0=12,1=12": tracks 0 and 1 one octave higher than the global --transpose.
                    foreach (var entry in NextValue().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var parts = entry.Split('=');
                        if (parts.Length != 2)
                        {
                            throw new ArgumentException($"--track-transpose expects <track>=<semitones>, e.g. 0=12 (got '{entry}').");
                        }

                        settings.TrackTransposes[int.Parse(parts[0], CultureInfo.InvariantCulture)] =
                            int.Parse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
                    }

                    break;
                case "--exclude-notes":
                    // "0=G3,0=G4": drop G3 and G4 from track 0. "0=G" drops every G in all octaves.
                    foreach (var entry in NextValue().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        settings.ExcludedNotes.Add(NoteExclusion.Parse(entry));
                    }

                    break;
                case "--volume":
                    // "2=0.6,3=0.6": track 2 and 3 at 60% volume. Repeating --volume is allowed too.
                    foreach (var entry in NextValue().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var parts = entry.Split('=');
                        if (parts.Length != 2)
                        {
                            throw new ArgumentException($"--volume expects <track>=<factor>, e.g. 2=0.6 (got '{entry}').");
                        }

                        settings.TrackVolumes[int.Parse(parts[0], CultureInfo.InvariantCulture)] =
                            double.Parse(parts[1], CultureInfo.InvariantCulture);
                    }

                    break;
                case "--hide":
                    // "1,3": tracks 1 and 3 are heard but get no picture. They must also be selected with --track.
                    foreach (var value in NextValue().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        settings.HiddenTracks.Add(int.Parse(value, CultureInfo.InvariantCulture));
                    }

                    break;
                case "--transpose": settings.Transpose = int.Parse(NextValue(), CultureInfo.InvariantCulture); break;
                case "--bpm-offset": settings.BpmOffset = double.Parse(NextValue(), CultureInfo.InvariantCulture); break;
                case "--sample-offset": settings.SampleOffsetSeconds = double.Parse(NextValue(), CultureInfo.InvariantCulture); break;
                case "--preview-start": settings.PreviewStartSeconds = double.Parse(NextValue(), CultureInfo.InvariantCulture); break;
                case "--include-drums": settings.IncludeDrums = true; break;
                case "--chords": settings.ChordMode = true; break;
                case "--balance-chords": settings.BalanceChordVolume = true; break;
                case "--hold-frame": settings.HoldLastFrame = true; break;
                case "--max-height": settings.MaxSplitScreenHeight = int.Parse(NextValue(), CultureInfo.InvariantCulture); break;
                case "--preview-height": settings.PreviewHeight = int.Parse(NextValue(), CultureInfo.InvariantCulture); break;
                case "--bad-apple":
                    // The video is optional: "--bad-apple" alone uses the default path.
                    settings.BadApplify = true;
                    if (argumentIndex + 1 < arguments.Length && !arguments[argumentIndex + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        settings.BadAppleVideoPath = NextValue();
                    }

                    break;
                case "--adsr": settings.Envelope = AdsrEnvelope.Parse(NextValue()); break;
                case "--track-adsr":
                    // "1=0.01,0.1,0.8,0.3": envelope for track 1 only. Repeat the option for more tracks.
                    {
                        var entry = NextValue();
                        var separator = entry.IndexOf('=');
                        if (separator <= 0 || !int.TryParse(entry[..separator], NumberStyles.Integer, CultureInfo.InvariantCulture, out var trackIndex))
                        {
                            throw new ArgumentException($"--track-adsr expects <track>=<attack>,<decay>,<sustain>,<release>, e.g. 1=0.01,0.1,0.8,0.3 (got '{entry}').");
                        }

                        settings.TrackEnvelopes[trackIndex] = AdsrEnvelope.Parse(entry[(separator + 1)..]);
                    }

                    break;
                case "--preview-length": settings.PreviewLengthSeconds = double.Parse(NextValue(), CultureInfo.InvariantCulture); break;
                case "--list-tracks": options.ListTracksOnly = true; break;
                default: throw new ArgumentException($"Unknown argument: {name}");
            }
        }

        return options;
    }
}
