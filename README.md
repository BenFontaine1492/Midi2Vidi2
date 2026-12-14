# Midi2Vidi2
Midi2Vidi2 turns MIDI files into videos. The videos are assembled from a recording of an instrument playing every note once (by default `assets/notes.mp4`): for each note of the song, the matching clip of the recording is shown and heard.

Everything is done in a GUI that runs in your browser.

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
winget install OpenJS.NodeJS.LTS
```

Node.js is only needed to build the GUI (a Vue app in `gui-src/`).

## Starting the app
Open a terminal in the folder that contains `Midi2Vidi.csproj` and run:

```
make startup
```

The first time, this installs the GUI's packages (`npm install` in `gui-src/`); every time, it builds the GUI into `gui/dist/` and starts the app. Without `make`, run the same steps by hand:

```
cd gui-src
npm install
npm run build
cd ..
dotnet run
```

The app opens in your browser at `http://127.0.0.1:5180`. Keep the terminal open while you work; press **Ctrl+C** there to stop the app. After the GUI is built once, `dotnet run` alone is enough.

To work on the GUI itself, run `make gui-dev` (a dev server with live reload at `http://localhost:5173`) and `dotnet run` in a second terminal.

## Using the GUI
At the top you choose the MIDI file; below it are six pages: **Arrange**, **Mixer**, **Sound**, **Video**, **Recordings** and **Output**. Settings are remembered per MIDI file in the browser; the instrument recordings are shared by all MIDI files.

### Choose a MIDI file
Pick a file from the list at the top. It lists the files in `midiFiles/` and `assets/`. To use a new one, click **Add MIDI file**: the file is copied into `midiFiles/` and its name is cleaned up (no spaces or special characters). Next to it you see the tempo, how many tracks are used and the length.

### Arrange
The **timeline** shows the notes of the used tracks. The amber box is the part that is previewed: **click or drag** on the timeline to move it.

The **track list** shows every track. Tick a track to use it:
- **One track** gives a full-screen video.
- **Several tracks** give a split-screen video (a grid) with all tracks mixed together.

Next to a track's name, a small icon tells how its instrument was identified; hover it for the details:
- a **tag**: by the track's name (e.g. "Clarinet"),
- a **keyboard**: by its MIDI instrument (tracks without a name are then named after it, shown underlined),
- **steps**: only by its pitch (how high it mostly plays).

Tracks with notes on the drum channel (10) are marked **drums** (or **drums + notes**). Tracks without notes (tempo and settings tracks) are only counted below the list. The **Changes** column sums up what differs from the defaults; "auto" marks values set by the automatic settings.

**Click a track** to open its settings on the right:
- **Recording**: the recording the track plays from. **Auto** takes the recording whose instrument matches the track's (e.g. a guitar recording for guitar tracks), else the default recording; or choose one by hand (**reset** goes back to auto). A bar compares the notes the track plays with the recorded ones, and the text below it tells which notes are moved by octaves and which ones still have no start time in the recording. With several recordings, the track list shows each track's recording under its name.
- **Volume**: loudness in the mix (1 = unchanged, 0.6 = 40 % quieter). **Back to automatic** undoes a volume set by hand.
- **Picture**: off = sound only: the track can be heard but takes no tile in the split screen. At least one used track must be shown.
- **Transpose**: extra semitones for this track, on top of "Transpose all tracks".
- **Exclude notes**: notes to leave out, e.g. `G3, F#2` or `Bb`. A name without octave (`G`) removes that note in every octave.
- **Note envelope**: shapes the volume of every note: **Attack** (fade in), **Decay** (fall to the sustain level), **Sustain** (volume while held), **Release** (how long the note rings on after it ends). Without a release, every note stops abruptly when the next one starts; 200–500 ms lets each note ring on under the next one. **Turn envelope off** resets the track; **Use envelope for all tracks** copies it to every track.

The preview plays at the top right (see [Preview and render](#preview-and-render)).

### Mixer
All tracks side by side as channel strips, for songs with many tracks. Per strip: the volume fader (double-click it to go back to the automatic volume), **On/Off** to use the track, and the eye to show the track's picture or make it sound only. Click a track's name to open it on the Arrange page.

Above the strips you can show **All** tracks, only the **Used** ones or the ones **Changed by hand**, group them by instrument family, and search by name. **Back to automatic** undoes all hand changes of volume and envelope.

### Sound
- **Transpose all tracks**: shifts every note before it is matched to the recording (12 = one octave up). Use it when the song is lower or higher than your instrument.
- **Tempo change**: plays the song faster or slower (in BPM; the whole song is stretched). The resulting tempo and length are shown below it.
- **Automatic volume regulation** (on by default): gives each track a volume that suits its instrument, so low instruments don't drown out the rest of an orchestral MIDI file, e.g. Tuba/Double bass 0.5, Cello/Bassoon 0.6, Trombone 0.7, Viola/Horn 0.8, Flute/Violin 1. The instrument is recognised from the track name (whole words and common abbreviations like `Vln`, `Vla`, `Celli`, `Cl`, `Tpt`, so library prefixes like "CLAIRE Flute Gen Arts A KS" still work), else from the MIDI instrument; if neither tells, lower tracks get quieter.
- **Automatic note shaping** (off by default): the same for the note envelope: soft attack and release for strings, winds and voices, a decaying sound for harp, piano and mallets.
  Both leave tracks you changed by hand and drum tracks alone.
- **Play chords**: every note of a chord can be heard, while the picture still shows the highest note. **Balance chord volume** makes notes played together quieter, so chords are about as loud as single notes.
- **Include drums** (on by default): play the notes on the drum channel (10) with the drum kit in `assets/drums`. Drums are only heard, they get no picture, so use at least one other track as well. The track's volume (and the velocity of each hit) sets how loud they are. A closed hi-hat cuts off a ringing open hi-hat. You can replace any file in `assets/drums` with your own sample of the same name.
- **Sample offset**: starts each recorded note a little later, e.g. to skip the noise of the pick.
- **Reset this song's settings** goes back to the defaults (the recordings are kept).

### Video
- **Split-screen size**: the whole split screen must fit into this 16:9 size; the tiles are scaled down. Larger sizes take much longer to render.
- **Preview resolution** (240p by default): previews are rendered this small, so they are fast. The full video is not affected.
- **Preview length**: how many seconds a preview renders (10 by default).
- **Resulting size**: the size of the full video and of the preview with the current tracks.
- **Keep picture during pauses**: pauses between notes keep showing the last picture instead of a black screen, so short pauses do not flicker.
- **BadApplify**: lays a black-and-white silhouette video, like the "Bad Apple!!" shadow-art video, over your video. Wherever the silhouette is black, the colors of your video are inverted. The sound is not changed.
  - **Silhouette video**: the black-and-white video to use (default `assets/badapple.mp4`). **It is not included**: click **Upload** to add your own (it is copied into `recordings/`). It is stretched to the size of your video and starts over if it is shorter than the song.

### Recordings
The recordings the video is made from; they are shared by all MIDI files. Every used track plays from one of them (see **Recording** on the Arrange page), so a song with guitar and piano tracks can show a guitar recording and a piano recording side by side. The tab shows a dot while a recording the song uses needs attention (no video, missing or unsaved timestamps); hover it to see which.

The list on the left shows every recording, whether it is ready and which tracks of the song play from it. Click one to edit it; **Add** starts a new one. Below the list:
- **Name** and **Instrument**: tracks of this instrument family play from this recording when their recording is "auto".
- **Make default**: the default recording (first in the list) plays every track whose instrument no recording matches.
- **Remove**: takes the recording off the list (its files stay); its tracks go back to auto.

In a split screen, every tile has the size of the first shown track's recording. A recording of another shape (e.g. a portrait phone video) keeps its shape with black bars, and one with another frame rate is converted to it.

For the open recording:
- **Video**: the recording. Click **Upload video** to use your own; it is copied into `recordings/`.
- **Timestamps file**: a text file with the start time of every note in the recording (see below). Typing a new name creates a new file when you save.
- **First recorded note**: the MIDI number of the lowest note in the recording (60 = C4, 62 = D4).

The selected note's start is placed on the sound of the recording:
- **Whole recording** shows the sound of the whole video with a tick per note start (amber = check, red = missing). Click a tick to jump to that note.
- **Zoom** shows the sound around the selected note. The **amber line** is its start: drag it (or click the wave) onto the point where the sound begins; the video shows the frame under the line. The dashed blue line is where the app hears the sound start; **Use detected** moves the line there. Scroll to zoom, Shift+scroll to move along the recording, or set the **Span**.
- With the zoom clicked, ← → move the line by 1 ms (Shift: 10 ms), ↑ ↓ or Enter select another note, and Space plays the note.
- **Play from line** plays the note up to the next one.

The note starts can also be edited as **Text** (the file itself) on the right. See [Using your own instrument recording](#using-your-own-instrument-recording).

### Output
**Render full video** renders the whole song into `output/` (named after the MIDI file, or the **File name** you enter). The page shows the progress of every step, the time left and the log. Lines in the log such as:
- `Note: ... moved by octaves`: some notes were lower or higher than the recording, so the same note one or more octaves away is used. This is normal.
- `Warning: ... became rests`: these notes could not be played at all and appear as black frames.

**Finished videos** lists the videos in `output/`; click one to watch it. **Open folder** shows the folder.

### Preview and render
The Arrange, Mixer, Sound and Video pages show the latest preview with these buttons:
- With **Auto preview** on, a new preview is rendered automatically shortly after you change any setting. A preview that is still running is restarted with the new settings; a full render is never interrupted.
- **Preview** renders the chosen part by hand; **Render full video** renders the whole song; **Cancel** stops the running render.

Rendered clips are cached in `.cache/`, so later previews and renders are faster.

## Using your own instrument recording
1. **Record** yourself playing every note once, one at a time, going up one semitone each, ideally with a short pause between the notes.
2. Open the **Recordings** page, click **Add** for a new recording (or pick the one to replace) and click **Upload video**. The video is copied into `recordings/`, and a new timestamps file next to it is chosen.
3. Click **Detect timestamps**. The app listens to the recording and finds where each note starts:
   - Each line of the result is one note: its start time in seconds, and its name as a `#` comment (text after `#` is ignored).
   - The first note found is set as **First recorded note**.
   - Lines marked `(check: ...)` deserve a listen. A `# MISSING` line means a note was not found: replace it with that note's start time, or the following notes are matched to the wrong recordings.
   - If notes are missed, try **Sensitivity** *high*; if noise is detected as notes, try *low*.
   - Detection covers the whole range of a piano (A0 to C8). The lowest notes of some instruments have no clear pitch: notes before the first clear one are still taken if they keep the same distance as the following notes, and are marked *check*.
4. **Check** the result: select a note (the ones marked *check* first), listen with **Play from line**, and drag the amber line in the **Zoom** onto the start of the sound if it is off. Give a missing note its time by clicking the wave where it starts.
5. Click **Save timestamps**. The preview is rendered again with your recording.
6. Set its **Instrument**, so tracks of that instrument use it by themselves, or choose it under **Recording** in a track's settings.

You can also write the timestamps by hand in the same editor: one start time per line, in seconds (see `assets/notesTimestamps.txt`).

## Troubleshooting
- **"Couldn't find a project to run" / "Es wurde kein ausführbares Projekt gefunden"**: the terminal is in the wrong folder. `cd` into the folder that contains `Midi2Vidi.csproj`.
- **"'ffmpeg' was not found"**: install FFmpeg (see Prerequisites). The program also finds it without a new terminal, in the winget folder, in `tools/ffmpeg/`, or in the folder set in `FFMPEG_DIR`.
- **The page does not open**: open the address printed in the terminal by hand. If port 5180 is taken, another port is used and printed there.
- **"The GUI is not built yet"**: run `make startup` (or `npm install` and `npm run build` in `gui-src/`, see [Starting the app](#starting-the-app)).
- **'npm' is not recognized**: install Node.js (see Prerequisites) and open a new terminal.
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
