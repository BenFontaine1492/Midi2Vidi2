using System.Globalization;

namespace Midi2Vidi.Video;

/// <summary>One recorded note inside the source video.</summary>
public sealed record NoteSample(int SampleIndex, int Pitch, double StartSeconds, double LengthSeconds);

/// <summary>
/// Maps MIDI pitches to the note recordings in the source video, based on a timestamps file
/// (one start time in seconds per recorded note, ascending chromatically from <see cref="BasePitch"/>).
/// </summary>
public sealed class NoteSampleLibrary
{
    private readonly List<NoteSample> samples;

    /// <param name="startOffsetSeconds">
    /// Shifts every recording's window by this amount (positive = later, e.g. to skip the pick attack).
    /// </param>
    public NoteSampleLibrary(
        IReadOnlyList<double> startTimestamps, double videoDurationSeconds, int basePitch, double startOffsetSeconds = 0)
    {
        startTimestamps = startTimestamps
            .Select(timestamp => Math.Clamp(timestamp + startOffsetSeconds, 0, videoDurationSeconds))
            .ToList();

        if (startTimestamps.Count == 0)
        {
            throw new ArgumentException("The timestamps file contains no timestamps.");
        }

        BasePitch = basePitch;
        samples = new List<NoteSample>(startTimestamps.Count);
        for (var sampleIndex = 0; sampleIndex < startTimestamps.Count; sampleIndex++)
        {
            var startSeconds = startTimestamps[sampleIndex];
            var endSeconds = sampleIndex + 1 < startTimestamps.Count
                ? startTimestamps[sampleIndex + 1]
                : videoDurationSeconds;

            if (endSeconds <= startSeconds)
            {
                throw new ArgumentException(
                    $"Timestamp #{sampleIndex + 1} ({startSeconds}s) is not before the next one ({endSeconds}s).");
            }

            samples.Add(new NoteSample(sampleIndex, basePitch + sampleIndex, startSeconds, endSeconds - startSeconds));
        }
    }

    public int BasePitch { get; }

    public int LowestPitch => samples[0].Pitch;

    public int HighestPitch => samples[^1].Pitch;

    public IReadOnlyList<NoteSample> Samples => samples;

    public static List<double> ReadTimestampsFile(string path) => ParseTimestamps(File.ReadAllText(path));

    /// <summary>
    /// Accepts values separated by commas, semicolons, whitespace or newlines (a trailing comma is fine).
    /// Everything after a # on a line is a comment. Throws a readable error for anything that is not a number.
    /// </summary>
    public static List<double> ParseTimestamps(string text)
    {
        var result = new List<double>();
        var withoutComments = string.Join('\n', text.Split('\n').Select(line => line.Split('#')[0]));
        foreach (var token in withoutComments.Split(new[] { ',', ';', '\n', '\r', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                throw new FormatException($"Timestamp #{result.Count + 1} is not a number: '{token}' (use a dot as decimal separator).");
            }

            result.Add(value);
        }

        return result;
    }

    /// <summary>
    /// Finds the recording for a pitch. Pitches outside the recorded range are moved by whole octaves into range.
    /// </summary>
    public bool TryResolve(int pitch, out NoteSample sample, out bool wasTransposed)
    {
        var resolvedPitch = pitch;
        while (resolvedPitch < LowestPitch)
        {
            resolvedPitch += 12;
        }

        while (resolvedPitch > HighestPitch)
        {
            resolvedPitch -= 12;
        }

        wasTransposed = resolvedPitch != pitch;
        if (resolvedPitch < LowestPitch)
        {
            // The recorded range is smaller than an octave and the pitch class is missing.
            sample = null!;
            return false;
        }

        sample = samples[resolvedPitch - BasePitch];
        return true;
    }
}
