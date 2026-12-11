# Midi2Vidi2
Midi2Vidi2 turns MIDI files into videos. The videos are assembled from a recording of an instrument playing every note once (by default `assets/notes.mp4`): for each note of the song, the matching clip of the recording is shown and heard.

Everything is done in a GUI that runs in your browser. A command line is available too, if you prefer it.

This application uses:
- the MidiParser by David Gouveia https://github.com/davidluzgouveia/midi-parser (included as source in `src/MidiParser.cs`)
- FFmpeg by the FFmpeg developers https://github.com/FFmpeg/FFmpeg (installed separately, see Prerequisites), in the Windows build by Gyan Doshi https://github.com/GyanD/codexffmpeg (`winget install Gyan.FFmpeg`)
- .NET by Microsoft and the .NET Foundation https://github.com/dotnet/runtime
- ASP.NET Core by Microsoft and the .NET Foundation https://github.com/dotnet/aspnetcore (the local web server for the GUI, part of the .NET SDK)
- the bad-apple-generator by belguawhale https://github.com/belguawhale/bad-apple-generator, from which we have shamelessy stolen the code for BadApplify

## Prerequisites
Install these once, then open a **new** terminal so they are on PATH:

```
winget install Microsoft.DotNet.SDK.10
winget install Gyan.FFmpeg
```

## Starting the app
Open a terminal in the folder that contains `Midi2Vidi.csproj` and run:

```
dotnet run -- --gui
```

(or `make startup`, if you have `make`). The app opens in your browser at `http://127.0.0.1:5180`. Keep the terminal open while you work; press **Ctrl+C** there to stop the app.

## Using the GUI
The page has three areas: the MIDI file at the top, **1. Tracks** and **2. Settings** on the left, and **3. Preview and render** on the right.

### Choose a MIDI file
Pick a file from the **MIDI file** list at the top. It lists the files in `midiFiles/` and `assets/`. To use a new one, click **Add MIDI file…**: the file is copied into `midiFiles/` and its name is cleaned up (no spaces or special characters).

Next to the list you see how many tracks the file has and its tempo.

### 1. Tracks
A MIDI file usually has several tracks (melody, bass, drums, …). Tick **Use** for the tracks you want in the video:

- **One track** gives a full-screen video.
- **Several tracks** give a split-screen video (side by side, or a grid) with all tracks mixed together.

To find the right track, look at its name (e.g. "Lead Guitar" or "Melody") and its note **Range**; melodies usually sit higher than bass parts. Tracks with no notes (tempo and settings tracks) are only counted below the table. Drum tracks are ignored unless **Include drums** is on; then they are played with the built-in drum kit (see below). Tracks with notes on the drum channel (10) are marked with an orange **drums** tag (or **drums + notes** if they also contain other notes), whatever their name.

Per track you can set:
- **Transpose**: extra semitones for this track, on top of "Transpose all tracks".
- **Volume**: loudness in the mix of several tracks (1 = unchanged, 0.6 = 40% quieter).
- **Sound only**: the track can be heard but gets no picture, so it takes no tile in the split screen. At least one used track must still be shown. Needs a recording with sound.
- **Exclude notes**: notes to leave out, e.g. `G3, F#2` or `Bb`. A name without octave (`G`) removes that note in every octave.
- **Envelope**: shows the track's ADSR envelope. **Click a track row** to edit it (see below).

### 2. Settings
The settings area has three tabs.

**Settings**
- **Transpose all tracks**: shifts every note before it is matched to the recording (12 = one octave up). Use it when the song is lower or higher than your instrument.
- **Sample offset**: starts each recorded note a little later, e.g. to skip the noise of the pick.
- **Tempo change**: plays the song faster or slower (in BPM; the whole song is stretched).
- **Include drums**: play the notes on the drum channel (10) with the drum kit in `assets/drums`. Drums are only heard, they get no picture, so select at least one other track as well. The track's volume (and the velocity of each hit) sets how loud they are. A closed hi-hat cuts off a ringing open hi-hat. You can replace any file in `assets/drums` with your own sample of the same name.
- **Play chords**: every note of a chord can be heard, while the picture still shows the highest note. **Balance chord volume** makes notes played together quieter, so chords are about as loud as single notes.
- **Instrument volumes** (on by default): sets each track's volume from the instrument in its name, so low instruments don't drown out the rest of an orchestral MIDI file, e.g. Tuba/Double bass 0.5, Cello/Bassoon 0.6, Trombone 0.7, Viola/Horn 0.8, Flute/Violin 1. Names are matched by whole words and common abbreviations (`Vln`, `Vla`, `Celli`, `Cl`, `Tpt`, `Tromb`, …), so library prefixes like "CLAIRE Flute Gen Arts A KS" still work. **Instrument envelopes** (off by default) does the same for the envelope: soft attack and release for strings, winds and voices, a decaying sound for harp, piano and mallets. Tracks you changed by hand and drum tracks are left alone; **Reset settings for this file** re-applies the presets everywhere.
- **Output file**: the name of the full video in `output/` (by default the name of the MIDI file).
- **Reset settings for this file** goes back to the defaults (the instrument recording is kept).

**Video settings**
- **Keep picture during pauses**: pauses between notes keep showing the last picture instead of a black screen, so short pauses do not flicker.
- **BadApplify**: lays a black-and-white silhouette video, like the "Bad Apple!!" shadow-art video, over your video. Wherever the silhouette is black, the colors of your video are inverted; where it is white, your video stays as it is. The sound is not changed.
  - **Silhouette video**: the black-and-white video to use (default `assets/badapple.mp4`). **It is not included**: click **Upload…** to add your own (it is copied into `recordings/`). It is stretched to the size of your video and starts over if it is shorter than the song. A preview shows the same part of it as the full video at that time.

**Envelope (ADSR)**

Shapes the volume of every note of one track. Choose the track in the list there, or click it in the track table. The sliders are:
- **Attack**: how long the note takes to fade in.
- **Decay**: how long it then takes to fall to the sustain level.
- **Sustain**: the volume while the note is held.
- **Release**: how long the note keeps ringing and fades out after it ends.

Without a release, every note stops abruptly when the next one starts, which can sound choppy. A release of 200–500 ms lets each note ring on under the next one. The drawing shows the shape of one note. **Turn envelope off** resets the track; **Use for all tracks** copies the envelope to every track.

**Instrument recording**

Which recording the video is made from. It is shared by all MIDI files.
- **Video**: the recording. Click **Upload video…** to use your own; it is copied into `recordings/`.
- **Timestamps**: a text file with the start time of every note in the recording (see below). Typing a new name creates a new file when you save.
- **First recorded note**: the MIDI number of the lowest note in the recording (60 = C4, 62 = D4).

The recording can be watched right there, and the timestamps can be edited below it. See [Using your own instrument recording](#using-your-own-instrument-recording).

### 3. Preview and render
The timeline shows the notes of the chosen tracks. The blue box is the part that will be previewed: **click or drag** on the timeline to move it. **Preview start** and **Length** (10 seconds by default) set it exactly.

- With **Auto preview** on, a new preview is rendered automatically shortly after you change any setting. A preview that is still running is restarted with the new settings; a full render is never interrupted.
- **Preview** renders the chosen part by hand.
- **Render full video** renders the whole song into `output/`. **Open output folder** shows it.
- **Cancel** stops the running render.

The preview plays right in the page. The **Log** below it shows what happened, for example:
- `Note: ... moved by octaves`: some notes were lower or higher than the recording, so the same note one or more octaves away is used. This is normal.
- `Warning: ... became rests`: these notes could not be played at all and appear as black frames.

The settings are remembered per MIDI file in the browser; the instrument recording is shared by all MIDI files. Rendered clips are cached in `.cache/`, so later previews and renders are faster.

## Using your own instrument recording
1. **Record** yourself playing every note once, one at a time, going up one semitone each, ideally with a short pause between the notes.
2. Open the **Instrument recording** tab and click **Upload video…**. The video is copied into `recordings/`, and a new timestamps file next to it is chosen.
3. Click **Detect timestamps**. The app listens to the recording and finds where each note starts:
   - Each line of the result is one note: its start time in seconds, and its name as a `#` comment (text after `#` is ignored).
   - The first note found is set as **First recorded note**.
   - Lines marked `(check: ...)` deserve a listen. A `# MISSING` line means a note was not found: replace it with that note's start time, or the following notes are matched to the wrong recordings.
   - If notes are missed, try **Sensitivity** *high*; if noise is detected as notes, try *low*.
4. **Check** the result: put the cursor on a line and click **Play note at cursor** to hear that note. To fix or add a time, pause the video where the note starts and click **Insert current time**.
5. Click **Save timestamps**. The preview is rendered again with your recording.

You can also write the timestamps by hand in the same editor: one start time per line, in seconds (see `assets/notesTimestamps.txt`).

## Command line
Everything the GUI does can also be done from the terminal, e.g. for scripting. Some examples:

```
dotnet run -- --midi midiFiles/dragonforce.mid --list-tracks
dotnet run -- --midi midiFiles/dragonforce.mid --track 1
dotnet run -- --midi midiFiles/dragonforce.mid --track 1,3 --out output/both.mp4 --adsr 0,0,1,0.3
dotnet run -- --detect-timestamps --video recordings/me.mp4 --out recordings/me_timestamps.txt
```

A `Makefile` wraps these commands as well (`make render MIDI=... TRACK=1`, `make detect VIDEO=...`, `make help` lists them).

| Option | Default | Meaning |
|---|---|---|
| `--gui` | | Start the GUI in the browser |
| `--port <number>` | `5180` | Port for the GUI. If it is taken, a free one is used |
| `--midi <file>` | `assets/fuchs.mid` | MIDI file to render |
| `--list-tracks` | | Only print the tracks, don't render |
| `--track <number>[,<number>...]` | first track with notes | Which track(s) to show. Several tracks become one split-screen video with mixed audio |
| `--out <file>` | `output/<midi name>.mp4` | Where to save the video (or the timestamps, with `--detect-timestamps`) |
| `--volume <track>=<factor>[,...]` | `1` for every track | Volume of each track in a multi-track mix, e.g. `2=0.6,3=0.6` |
| `--hide <track>[,...]` | | Tracks (also given with `--track`) that are heard but get no picture |
| `--exclude-notes <track>=<note>[,...]` | | Remove notes from a track, e.g. `0=G3` (only G3) or `0=G` (every G). Matched before transposing |
| `--transpose <semitones>` | `0` | Shift all notes before matching them to the recording (`12` = one octave up) |
| `--track-transpose <track>=<semitones>[,...]` | | Extra shift for single tracks, added on top of `--transpose` |
| `--sample-offset <seconds>` | `0` | Start every recorded clip later (positive) or earlier (negative) |
| `--bpm-offset <bpm>` | `0` | Change the tempo, e.g. `-20` = 20 BPM slower |
| `--include-drums` | off | Play the drum channel (10) with the drum kit in `assets/drums` (sound only, no picture) |
| `--chords` | off | Hear every note of a chord. The picture still shows the highest note |
| `--balance-chords` | off | With `--chords`: notes sounding together get quieter, so chords are about as loud as single notes |
| `--hold-frame` | off | Pauses between notes keep showing the last picture instead of a black screen, so short pauses do not flicker. The sound is unchanged |
| `--max-height <pixels>` | 1080 | A split-screen video must fit into a 16:9 box this high (1080 = 1920x1080); with many tracks the tiles are scaled down. `0` = no limit |
| `--preview-height <pixels>` | 240 | A preview (`--preview-start`) must fit into a 16:9 box this high, so it renders fast. `0` = same size as the full video |
| `--bad-apple [<file>]` | off (`assets/badapple.mp4`) | Invert the colors wherever the black-and-white silhouette video `<file>` is black (e.g. the "Bad Apple!!" video, not included). In the `Makefile`: `BAD_APPLE=1 BAD_APPLE_VIDEO=<file>` |
| `--adsr <a>,<d>,<s>,<r>` | `0,0,1,0` (off) | Note envelope: attack, decay and release in seconds, sustain level 0..1, e.g. `0.01,0.1,0.8,0.3` |
| `--track-adsr <track>=<a>,<d>,<s>,<r>` | | Envelope for one track, overrides `--adsr`. Repeat for several tracks |
| `--preview-start <seconds>` | | Render only a preview, starting there (written to `output/<name>_preview.mp4`) |
| `--preview-length <seconds>` | `10` | Length of that preview |
| `--video <file>` | `assets/notes.mp4` | Recording of the individual notes |
| `--timestamps <file>` | `assets/notesTimestamps.txt` | Start time of each note in that recording |
| `--base-pitch <number>` | `62` (D4) | MIDI number of the first note in the recording |
| `--detect-timestamps` | | Find the note start times in `--video` and print them (or write them to `--out`) |
| `--sensitivity <0..1>` | `0.5` | With `--detect-timestamps`: higher finds quieter notes, lower ignores more noise |

## Troubleshooting
- **"Couldn't find a project to run" / "Es wurde kein ausführbares Projekt gefunden"**: the terminal is in the wrong folder. `cd` into the folder that contains `Midi2Vidi.csproj`.
- **"'ffmpeg' was not found"**: install FFmpeg (see Prerequisites). The program also finds it without a new terminal, in the winget folder, in `tools/ffmpeg/`, or in the folder set in `FFMPEG_DIR`.
- **The page does not open**: open the address printed in the terminal by hand. If port 5180 is taken, another port is used and printed there.
- **The uploaded video does not play in the page**: the browser cannot show every format (e.g. `.mkv`, `.avi`). Rendering still works; convert it to `.mp4` to watch it in the page.
- **The video looks wrong after changing the recording or the timestamps**: delete the `.cache/` folder. Normally this isn't needed, because the cache detects such changes by itself.

## How it works
1. The MIDI file is parsed, and tick times are converted to seconds, following every tempo change.
2. The notes of each chosen track are reduced to one melody line (during chords the highest note wins). Gaps become rests (black screen, silence). This line is what the picture shows.
3. Each note is mapped to its clip in the recording using the timestamps file. Notes outside the recorded range are moved by octaves.
4. Each distinct note/length clip is cut once with FFmpeg (in parallel) and stored in `.cache/`. Then all clips are joined, aligned to video frames.
5. In chord mode, or when an envelope is set, the sound is built separately: the audio of each recorded note is extracted once (cached), every note is mixed at its own start time with its attack/decay/sustain/release shape (the release keeps playing the recording after the note ends, overlapping the next notes), and the mix replaces the sound of the video.
6. Several tracks are tiled into a split-screen video and their sound is mixed.
7. With BadApplify, the silhouette video is turned into a black/white mask (brightness below 50% = black) and the colors of the finished video are inverted where the mask is black.

Detecting timestamps finds note starts from sudden changes in the sound (spectral flux), measures each note's pitch (YIN), and uses the expected rising semitone steps to correct octave mistakes, drop repeated notes and look again where a note is missing.
