namespace Midi2Vidi.Midi;

/// <summary>
/// Pairs NoteOn/NoteOff events of a track into <see cref="NoteEvent"/>s with times in seconds.
/// </summary>
public sealed class NoteExtractor
{
    /// <summary>General MIDI percussion channel (1-based, as reported by the parser).</summary>
    public const int DrumChannel = 10;

    private readonly MidiParser midiFile;
    private readonly TempoMap tempoMap;

    public NoteExtractor(MidiParser midiFile, TempoMap tempoMap)
    {
        this.midiFile = midiFile;
        this.tempoMap = tempoMap;
    }

    public IReadOnlyList<TrackSummary> SummarizeTracks(bool includeDrums = false)
    {
        var summaries = new List<TrackSummary>();
        foreach (var track in midiFile.Tracks)
        {
            var notes = ExtractNotes(track.Index, includeDrums);
            var name = track.TextEvents
                .Where(textEvent => textEvent.TextEventType == TextEventType.TrackName)
                .Select(textEvent => textEvent.Value.Trim('\0', ' '))
                .FirstOrDefault(value => value.Length > 0) ?? "(unnamed)";

            summaries.Add(new TrackSummary(
                track.Index,
                name,
                notes.Count,
                notes.Count > 0 ? notes.Min(note => note.Pitch) : 0,
                notes.Count > 0 ? notes.Max(note => note.Pitch) : 0,
                notes.Select(note => note.Channel).Distinct().Order().ToList()));
        }

        return summaries;
    }

    /// <summary>
    /// The General MIDI instrument (program 0..127) the track starts with, or null when it sets none.
    /// Program changes on the drum channel select drum kits, not instruments, and are ignored.
    /// </summary>
    public int? FirstProgram(int trackIndex) =>
        midiFile.Tracks[trackIndex].MidiEvents
            .Where(midiEvent => midiEvent.MidiEventType == MidiEventType.ProgramChange && midiEvent.Channel != DrumChannel)
            .OrderBy(midiEvent => midiEvent.Time)
            .Select(midiEvent => (int?)midiEvent.Arg2)
            .FirstOrDefault();

    public List<NoteEvent> ExtractNotes(int trackIndex, bool includeDrums = false)
    {
        var track = midiFile.Tracks[trackIndex];
        var notes = new List<NoteEvent>();

        // Queue of start ticks per (channel, pitch): handles retriggered / overlapping identical notes in FIFO order.
        var openNotes = new Dictionary<(int Channel, int Pitch), Queue<(int Tick, int Velocity)>>();
        var lastTick = 0;

        // OrderBy is stable, so events at the same tick keep their file order.
        foreach (var midiEvent in track.MidiEvents.OrderBy(midiEvent => midiEvent.Time))
        {
            lastTick = Math.Max(lastTick, midiEvent.Time);

            var isNoteOn = midiEvent.MidiEventType == MidiEventType.NoteOn;
            var isNoteOff = midiEvent.MidiEventType == MidiEventType.NoteOff;
            if (!isNoteOn && !isNoteOff)
            {
                continue;
            }

            if (!includeDrums && midiEvent.Channel == DrumChannel)
            {
                continue;
            }

            var key = (midiEvent.Channel, midiEvent.Note);
            if (isNoteOn)
            {
                if (!openNotes.TryGetValue(key, out var pendingStartTicks))
                {
                    pendingStartTicks = new Queue<(int Tick, int Velocity)>();
                    openNotes[key] = pendingStartTicks;
                }

                pendingStartTicks.Enqueue((midiEvent.Time, midiEvent.Velocity));
            }
            else if (openNotes.TryGetValue(key, out var pendingStartTicks) && pendingStartTicks.Count > 0)
            {
                AddNote(notes, trackIndex, key, pendingStartTicks.Dequeue(), midiEvent.Time);
            }
        }

        // Notes that never received a NoteOff last until the end of the track.
        foreach (var (key, pendingStartTicks) in openNotes)
        {
            while (pendingStartTicks.Count > 0)
            {
                AddNote(notes, trackIndex, key, pendingStartTicks.Dequeue(), lastTick);
            }
        }

        return notes
            .OrderBy(note => note.StartSeconds)
            .ThenByDescending(note => note.Pitch)
            .ToList();
    }

    private void AddNote(
        List<NoteEvent> notes, int trackIndex, (int Channel, int Pitch) key, (int Tick, int Velocity) start, int endTick)
    {
        if (endTick <= start.Tick)
        {
            return;
        }

        notes.Add(new NoteEvent(
            key.Pitch,
            tempoMap.TicksToSeconds(start.Tick),
            tempoMap.TicksToSeconds(endTick),
            trackIndex,
            key.Channel,
            start.Velocity));
    }
}
