# Midi2Vidi2
C# application that turns MIDI files into videos. The videos are assembled from a recording of every note being played once (`assets/notes.mp4`).

This application uses:
- the MidiParser by David Gouveia https://github.com/davidluzgouveia/midi-parser (included as source in `src/MidiParser.cs`)
- FFmpeg by the FFmpeg developers https://github.com/FFmpeg/FFmpeg (installed separately, see Prerequisites), in the Windows build by Gyan Doshi https://github.com/GyanD/codexffmpeg (`winget install Gyan.FFmpeg`)
- .NET by Microsoft and the .NET Foundation https://github.com/dotnet/runtime
- ASP.NET Core by Microsoft and the .NET Foundation https://github.com/dotnet/aspnetcore (the local web server for the GUI, part of the .NET SDK)

## Prerequisites
Install these once, then open a **new** terminal so they are on PATH:

```
winget install Microsoft.DotNet.SDK.10
winget install Gyan.FFmpeg
```

## Quick start: the GUI
```
make startup
```

This starts the app and opens it in your browser (at `http://127.0.0.1:5180`). Press **Ctrl+C** in the terminal to stop it.

1. **MIDI file**: pick a file from `midiFiles/`, or click **Add MIDI file…** to copy one there. Its name is cleaned up automatically.
2. **Tracks**: tick the tracks to use. Several tracks become a split-screen video. Per track you can set an extra transpose, the volume in the mix, and notes to remove (e.g. `G3, F#`). Click a track to open its envelope (ADSR).
3. **Settings**: transpose, sample offset, tempo change, drums, chords and the output file name. With **Play chords** every note of a chord can be heard, while the picture still shows the highest note. **Balance chord volume** makes notes played together quieter, so chords are about as loud as single notes. The recording (video, timestamps, first note) is set in the **Instrument recording** tab. There you can **upload your own video** (it is copied to `recordings/`), watch it, and **edit the timestamps** file: pause the video where a note starts and click **Insert current time**; **Play note at cursor** plays one note to check it. Saving a new file name creates it. **Detect timestamps** listens to the recording and finds the start of every note automatically (see below).
   The **Envelope (ADSR)** tab shapes the volume of the notes of one track (pick it there or click it in the track list) with sliders: **Attack** (fade in), **Decay** (fall to the sustain level), **Sustain** (volume while the note is held) and **Release** (fade out after the note ends). A release lets each note ring on under the next one, so the video no longer sounds choppy. **Use for all tracks** copies the envelope to every track.
4. **Preview**: click or drag on the timeline to choose the part to preview (10 seconds by default, change it under **Length**). With **Auto preview** on, every change of a setting renders a new preview automatically (a running preview is restarted; a full render is never interrupted). Otherwise click **Preview**.
5. **Render full video** writes the whole song to `output/`.

The settings are remembered per MIDI file in the browser; the instrument recording (video, timestamps, first note) is shared by all MIDI files. Rendered clips are cached, so later previews and the full render are faster.

## Command line with make
The `Makefile` also wraps the command line. Settings are passed as variables:

```
make list-tracks MIDI=midiFiles/dragonforce.mid
make render MIDI=midiFiles/dragonforce.mid TRACK=1
make render MIDI=midiFiles/dragonforce.mid TRACK=1,3 OUT=output/both.mp4
make render MIDI=midiFiles/dragonforce.mid TRACK=1 BPM_OFFSET=-20 SAMPLE_OFFSET=0.04
make clean-cache
make help
```

Variables: `MIDI`, `TRACK`, `OUT`, `BASE_PITCH`, `TRANSPOSE` (default `12`), `TRACK_TRANSPOSE` (e.g. `0=12,1=12`), `SAMPLE_OFFSET` (default `0.06`), `BPM_OFFSET`, `VOLUME` (e.g. `2=0.6,3=0.6`), `EXCLUDE` (e.g. `0=G3`), `VIDEO`, `TIMESTAMPS`, `CHORDS=1`, `BALANCE_CHORDS=1`. An empty variable uses the program's default, e.g. `TRANSPOSE=` turns transposing off.

## Guide: creating a video from a new MIDI file

### 1. Add the MIDI file
Copy the `.mid` file into `midiFiles/`. Give it a short name without spaces or special characters, e.g. `dragonforce.mid`. Long names with dashes like `—`, brackets or spaces are hard to type correctly in the terminal.

To rename a file that is already there, type the start of its name and press **Tab** to auto-complete it:

```
Rename-Item "midiFiles\DragonForce — Through the Fire and Flames (2) [MIDIfind.com].mid" "dragonforce.mid"
```

### 2. Look at the tracks
```
dotnet run -- --midi midiFiles/dragonforce.mid --list-tracks
```

Example output:

```
Format 1, 2 track(s), 384 ticks/quarter, start tempo 108 BPM, 0 tempo change(s)
  Track  0: (unnamed)                (no notes)
  Track  1: unbenannt                   46 notes, D4..D5, channel(s) 1
```

The video shows **one track** at a time. To choose one:
- Use the track name, e.g. "Lead Guitar", "Vocals" or "Melody".
- Look at the note range. Melodies usually sit higher than bass or rhythm parts.
- Tracks marked `(no notes)` usually hold only the tempo and other song settings. Skip them.
- Drum tracks (MIDI channel 10) are ignored, because drums have no pitch.

### 3. Render the video
```
dotnet run -- --midi midiFiles/dragonforce.mid --track 1
```

The video is written to `output/dragonforce.mp4`, named after the MIDI file. If you leave out `--track`, the first track that has notes is used.

The end of the output tells you how it went:

```
Timeline: 64 clips, 14 distinct. Cache: ...
Note: 26 note(s) were outside the recorded range and moved by octaves.
Done in 1.4s: E:\GD\GD-Github\Midi2Vidi2\output\dragonforce.mp4
```

- `Note: ... moved by octaves`: some notes were lower or higher than the recording, so a recorded note one or more octaves away is shown instead. This is normal.
- `Warning: ... became rests`: these notes could not be shown at all, and appear as black frames.

### 4. Try other tracks
Run step 3 again with another `--track` number. Each render overwrites the previous video unless you pick a file name with `--out`:

```
dotnet run -- --midi midiFiles/dragonforce.mid --track 2 --out output/dragonforce-track2.mp4
```

## All options

| Option | Default | Meaning |
|---|---|---|
| `--midi <file>` | `assets/fuchs.mid` | MIDI file to render |
| `--track <number>[,<number>...]` | first track with notes | Which track(s) to show (see `--list-tracks`). Several tracks become one split-screen video with mixed audio |
| `--volume <track>=<factor>[,...]` | `1` for every track | Volume of each track in a multi-track mix, e.g. `2=0.6,3=0.6` = tracks 2 and 3 at 60% (40% quieter) |
| `--exclude-notes <track>=<note>[,...]` | | Remove notes from a track before rendering, e.g. `0=G3` (only G3) or `0=G` (every G). Matched before `--transpose` |
| `--transpose <semitones>` | `0` | Shift all notes before matching them to the recording (`12` = one octave up) |
| `--track-transpose <track>=<semitones>[,...]` | | Extra shift for single tracks, added on top of `--transpose`, e.g. `0=12,1=12` |
| `--sample-offset <seconds>` | `0` | Start every recorded clip later (positive) or earlier (negative), e.g. `0.06` to skip the pick attack |
| `--bpm-offset <bpm>` | `0` | Change the tempo, e.g. `-20` = 20 BPM slower; the whole song is stretched |
| `--list-tracks` | | Only print the tracks, don't render |
| `--preview-start <seconds>` | | Render only a preview (10 seconds, see `--preview-length`), starting there (written to `output/<name>_preview.mp4`) |
| `--gui` | | Start the GUI in the browser (`make startup`) |
| `--port <number>` | `5180` | Port for the GUI. If it is taken, a free one is used |
| `--out <file>` | `output/<midi name>.mp4` | Where to save the video |
| `--include-drums` | off | Also use notes on the drum channel (10) |
| `--chords` | off | Hear every note of a chord. The picture still shows the highest note |
| `--balance-chords` | off | With `--chords`: notes sounding together get quieter (1/√n), so chords are about as loud as single notes. Without it a limiter only catches the peaks |
| `--adsr <a>,<d>,<s>,<r>` | `0,0,1,0` (off) | Note envelope: attack, decay and release in seconds, sustain level 0..1, e.g. `0.01,0.1,0.8,0.3`. The release lets notes ring on after they end (`make render ... ADSR=0,0,1,0.3`) |
| `--track-adsr <track>=<a>,<d>,<s>,<r>` | | Envelope for one track, overrides `--adsr`. Repeat the option for several tracks, e.g. `--track-adsr 1=0,0,1,0.4` |
| `--preview-length <seconds>` | `10` | Length of the preview rendered with `--preview-start` |
| `--video <file>` | `assets/notes.mp4` | Recording of the individual notes |
| `--timestamps <file>` | `assets/notesTimestamps.txt` | Start time of each note in that recording |
| `--base-pitch <number>` | `62` (D4) | MIDI number of the first note in the recording |

## Using your own instrument recording
1. Record yourself playing each note once, going up one semitone at a time.
2. Write the start time of each note in seconds into a text file, one value per line (see `assets/notesTimestamps.txt`).
3. Render with your files. Set `--base-pitch` to the MIDI number of your first note (60 = C4, 62 = D4):

```
dotnet run -- --midi midiFiles/entchen.mid --video assets/myInstrument.mp4 --timestamps assets/myTimestamps.txt --base-pitch 60
```

### Detecting the timestamps automatically
Record the notes one at a time, going up a semitone each, ideally with a short pause between them. Then click **Detect timestamps** in the GUI, or run `make detect VIDEO=recordings/me.mp4 OUT=recordings/me_timestamps.txt`.

- Note starts are found from sudden changes in the sound (spectral flux), and each note's pitch is measured (YIN).
- The first note found sets **First recorded note**. Notes that sound twice are dropped, octave mistakes are corrected, and where a note is missing the gap is searched again more sensitively.
- Each line gets the note name as a `#` comment. Lines marked `(check: ...)` deserve a listen; a `# MISSING` line means that note was not found and its time has to be filled in by hand.
- Use **Sensitivity** *low* for noisy recordings and *high* when quiet notes are missed.

## Troubleshooting
- **"Es wurde kein ausführbares Projekt gefunden" / "Couldn't find a project to run"**: you are in the wrong folder. `cd` into the folder that contains `Midi2Vidi.csproj`.
- **"'ffmpeg' was not found"**: install FFmpeg (see Prerequisites). The program also finds it without a new terminal, in the winget folder, in `tools/ffmpeg/`, or in the folder set in `FFMPEG_DIR`.
- **"File not found"**: check the spelling of the MIDI file name, or rename the file (step 1).
- **The video looks wrong after changing the recording or the timestamps**: delete the `.cache/` folder. Normally this isn't needed, because the cache detects such changes by itself.

## How it works
1. The MIDI file is parsed, and tick times are converted to seconds, following every tempo change.
2. The notes of the chosen track are reduced to one melody line (during chords the highest note wins). Gaps become rests (black screen, silence). This line is what the picture shows.
   In chord mode, or when an envelope is set, the sound is built separately: the audio of each recorded note is extracted once (cached), every note of the track is mixed at its own start time, each note gets its attack/decay/sustain/release volume shape (the release keeps playing the recording after the note ends, overlapping the next notes), and the mix replaces the sound of the rendered video.
3. Each note is mapped to its clip in the recording using the timestamps file. Notes outside the recorded range are moved by octaves.
4. Each distinct note/length clip is cut once with FFmpeg (in parallel) and stored in `.cache/`. Then all clips are joined, aligned to video frames.
