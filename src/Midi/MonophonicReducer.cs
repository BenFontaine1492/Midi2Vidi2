namespace Midi2Vidi.Midi;

/// <summary>A gapless piece of the timeline: either one sounding pitch or a rest (Pitch == null).</summary>
public sealed record Segment(int? Pitch, double StartSeconds, double EndSeconds)
{
    public double DurationSeconds => EndSeconds - StartSeconds;

    public bool IsRest => Pitch is null;
}

/// <summary>
/// Reduces (possibly polyphonic) notes to a single line: at every moment the highest sounding note wins.
/// The result covers the timeline from 0 to the end of the last note without gaps.
/// </summary>
public static class MonophonicReducer
{
    public static List<Segment> Reduce(IReadOnlyList<NoteEvent> notes)
    {
        var segments = new List<Segment>();
        if (notes.Count == 0)
        {
            return segments;
        }

        var notesByStart = notes.OrderBy(note => note.StartSeconds).ToList();
        var boundaries = notes
            .SelectMany(note => new[] { note.StartSeconds, note.EndSeconds })
            .Append(0.0)
            .Distinct()
            .Order()
            .ToList();

        var activeNotes = new List<NoteEvent>();
        var nextNoteIndex = 0;

        for (var boundaryIndex = 0; boundaryIndex < boundaries.Count - 1; boundaryIndex++)
        {
            var sliceStart = boundaries[boundaryIndex];
            var sliceEnd = boundaries[boundaryIndex + 1];

            activeNotes.RemoveAll(note => note.EndSeconds <= sliceStart);

            var pitchesStruckNow = new HashSet<int>();
            while (nextNoteIndex < notesByStart.Count && notesByStart[nextNoteIndex].StartSeconds <= sliceStart)
            {
                var startingNote = notesByStart[nextNoteIndex++];
                activeNotes.Add(startingNote);
                pitchesStruckNow.Add(startingNote.Pitch);
            }

            int? highestPitch = activeNotes.Count > 0 ? activeNotes.Max(note => note.Pitch) : null;

            var previous = segments.Count > 0 ? segments[^1] : null;
            var isRepeatedStrike = highestPitch is int pitch && pitchesStruckNow.Contains(pitch);
            if (previous is not null && previous.Pitch == highestPitch && !isRepeatedStrike)
            {
                // Same note keeps sounding (or the rest continues): extend the current segment.
                segments[^1] = previous with { EndSeconds = sliceEnd };
            }
            else
            {
                segments.Add(new Segment(highestPitch, sliceStart, sliceEnd));
            }
        }

        return segments;
    }
}
