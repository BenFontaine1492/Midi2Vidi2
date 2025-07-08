
using Midi2Vidi;

var midiFile = new MidiParser("/home/developer/VSCodeprojects/Midi2Vidi2/Midi2Vidi/midiFiles/bruderjakob.mid");


// 0 = single-track, 1 = multi-track, 2 = multi-pattern
var midiFileformat = midiFile.Format;

// also known as pulses per quarter note
var ticksPerQuarterNote = midiFile.TicksPerQuarterNote;

foreach(var track in midiFile.Tracks)
{
    foreach(var midiEvent in track.MidiEvents)
    {
        if (midiEvent.MidiEventType == MidiEventType.NoteOn)
        {
            var channel = midiEvent.Channel;
            var note = midiEvent.Note;
            var velocity = midiEvent.Velocity;
            Console.Write(note + " " + velocity + " " + channel +  "\n" );
        }
    }

    foreach(var textEvent in track.TextEvents)
    {
        if (textEvent.TextEventType == TextEventType.Lyric)
        {
            var time = textEvent.Time;
            var text = textEvent.Value;
            Console.Write(time + " " + text + "\n");
        }
    }    
}
