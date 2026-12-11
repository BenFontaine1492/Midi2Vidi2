namespace Midi2Vidi.Midi;

/// <summary>
/// Converts absolute MIDI ticks to seconds, honouring every tempo change in the file.
/// </summary>
public sealed class TempoMap
{
    private const int DefaultMicrosecondsPerQuarterNote = 500_000; // 120 BPM

    private readonly int ticksPerQuarterNote;
    private readonly List<TempoSection> sections = new();

    private readonly record struct TempoSection(int StartTick, double StartSeconds, int MicrosecondsPerQuarterNote);

    public TempoMap(MidiParser midiFile)
    {
        ticksPerQuarterNote = midiFile.TicksPerQuarterNote;

        // Tempo events live in track 0 for format 1, but collecting them from all tracks is harmless and more robust.
        var tempoChanges = midiFile.Tracks
            .SelectMany(track => track.MidiEvents)
            .Where(midiEvent => midiEvent.MidiEventType == MidiEventType.MetaEvent
                                && midiEvent.MetaEventType == MetaEventType.Tempo
                                && midiEvent.Data > 0)
            .OrderBy(midiEvent => midiEvent.Time)
            .ToList();

        sections.Add(new TempoSection(0, 0.0, DefaultMicrosecondsPerQuarterNote));

        foreach (var tempoChange in tempoChanges)
        {
            var previous = sections[^1];
            if (tempoChange.Time == previous.StartTick)
            {
                // A tempo change at the same tick replaces the previous one.
                sections[^1] = previous with { MicrosecondsPerQuarterNote = tempoChange.Data };
                continue;
            }

            var startSeconds = previous.StartSeconds
                + TickSpanToSeconds(tempoChange.Time - previous.StartTick, previous.MicrosecondsPerQuarterNote);
            sections.Add(new TempoSection(tempoChange.Time, startSeconds, tempoChange.Data));
        }
    }

    public double InitialBpm => 60_000_000.0 / sections[0].MicrosecondsPerQuarterNote;

    public int TempoChangeCount => sections.Count - 1;

    public double TicksToSeconds(int tick)
    {
        // Binary search for the last section starting at or before the tick: some files have tens of thousands of
        // tempo changes and millions of notes, where a linear search took hours.
        var low = 0;
        var high = sections.Count - 1;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (sections[middle].StartTick <= tick)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        var section = sections[low];
        return section.StartSeconds + TickSpanToSeconds(tick - section.StartTick, section.MicrosecondsPerQuarterNote);
    }

    private double TickSpanToSeconds(int tickSpan, int microsecondsPerQuarterNote) =>
        tickSpan / (double)ticksPerQuarterNote * microsecondsPerQuarterNote / 1_000_000.0;
}
