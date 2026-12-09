namespace Midi2Vidi.Midi;

/// <summary>A single played note with absolute start and end times in seconds and its MIDI velocity (1..127).</summary>
public sealed record NoteEvent(int Pitch, double StartSeconds, double EndSeconds, int TrackIndex, int Channel, int Velocity = 100);

/// <summary>Overview of one MIDI track, used to help choose which track to render.</summary>
public sealed record TrackSummary(
    int TrackIndex, string Name, int NoteCount, int LowestPitch, int HighestPitch, IReadOnlyList<int> Channels)
{
    public override string ToString()
    {
        if (NoteCount == 0)
        {
            return $"Track {TrackIndex,2}: {Name,-24} (no notes)";
        }

        return $"Track {TrackIndex,2}: {Name,-24} {NoteCount,5} notes, "
            + $"{NoteNames.ToName(LowestPitch)}..{NoteNames.ToName(HighestPitch)}, "
            + $"channel(s) {string.Join(",", Channels)}";
    }
}

public static class NoteNames
{
    private static readonly string[] PitchClassNames =
        { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };

    /// <summary>Scientific pitch notation, MIDI 60 = C4.</summary>
    public static string ToName(int pitch) => $"{PitchClassNames[pitch % 12]}{pitch / 12 - 1}";
}
